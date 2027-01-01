Option Strict Off

Imports System.Collections.Concurrent
Imports System.Threading
Imports Microsoft.Diagnostics.Tracing.Parsers
Imports Microsoft.Diagnostics.Tracing.Parsers.Kernel
Imports Microsoft.Diagnostics.Tracing.Session

Namespace DiskSentry

    ''' <summary>
    ''' Watches every physical disk read and write through the Windows kernel trace (ETW), like Resource Monitor's Disk tab,
    ''' and feeds the live table, the per-day history and the alerts. Needs administrator rights.
    ''' Most programs write into the Windows file cache and Windows writes that to disk later as "System"; the file writes
    ''' are traced too, so those cache flushes are credited to the program that last wrote the file.
    ''' </summary>
    Public Class WriteMonitor
        Implements IDisposable

        Public Const SessionName As String = "DiskSentry-Monitor"

        Private ReadOnly _live As IoAggregator
        Private ReadOnly _ledger As WriteLedger
        Private ReadOnly _alerts As AlertTracker
        Private _session As TraceEventSession
        Private _thread As Thread
        Private ReadOnly _names As New ConcurrentDictionary(Of Integer, String)
        Private ReadOnly _cache As New CacheAttribution()
        Private _events As Long
        Private _cacheCredited As Long

        Public Property LastError As String = ""
        Public ReadOnly Property Programs As New ProgramInfoCache()

        ''' <summary>Bytes written per disk since the monitor started (for the header).</summary>
        Public ReadOnly Property WrittenPerDisk As New ConcurrentDictionary(Of Integer, Long)

        Public Sub New(live As IoAggregator, ledger As WriteLedger, alerts As AlertTracker)
            _live = live
            _ledger = ledger
            _alerts = alerts
        End Sub

        Public ReadOnly Property IsRunning As Boolean
            Get
                Return _session IsNot Nothing
            End Get
        End Property

        Public ReadOnly Property EventCount As Long
            Get
                Return Interlocked.Read(_events)
            End Get
        End Property

        Public ReadOnly Property CacheCreditedBytes As Long
            Get
                Return Interlocked.Read(_cacheCredited)
            End Get
        End Property

        Public Function Start() As Boolean
            [Stop]()
            LastError = ""
            Try
                NativeLoader.EnsureKernelTraceControl()
                ' a session left over from a crash would block a new one with the same name
                Try
                    Using old As New TraceEventSession(SessionName, TraceEventSessionOptions.Attach)
                        old.Stop()
                    End Using
                Catch
                End Try
                _session = New TraceEventSession(SessionName) With {.BufferSizeMB = 64}
                _session.EnableKernelProvider(KernelTraceEventParser.Keywords.Process Or KernelTraceEventParser.Keywords.DiskIO Or
                                              KernelTraceEventParser.Keywords.DiskFileIO Or KernelTraceEventParser.Keywords.FileIOInit Or
                                              KernelTraceEventParser.Keywords.FileIO)
                Dim k = _session.Source.Kernel
                AddHandler k.DiskIORead, Sub(d As DiskIOTraceData) OnDisk(d, False)
                AddHandler k.DiskIOWrite, Sub(d As DiskIOTraceData) OnDisk(d, True)
                AddHandler k.FileIOWrite, AddressOf OnFileWrite
                AddHandler k.ProcessStart, Sub(d As ProcessTraceData) SeenProcess(d)
                AddHandler k.ProcessDCStart, Sub(d As ProcessTraceData) SeenProcess(d)
                AddHandler k.ProcessStop, Sub(d As ProcessTraceData) _cache.ProcessExited(d.ProcessID)

                Dim s = _session
                _thread = New Thread(Sub()
                                         Try
                                             s.Source.Process()
                                         Catch ex As Exception
                                             LastError = ex.Message
                                             Log.Write("Write monitoring stopped", ex)
                                         End Try
                                     End Sub) With {.IsBackground = True, .Name = "DiskSentry monitor"}
                _thread.Start()
                Return True
            Catch ex As Exception
                LastError = ex.Message
                Log.Write("Write monitoring could not start", ex)
                Try
                    If _session IsNot Nothing Then _session.Dispose()
                Catch
                End Try
                _session = Nothing
                Return False
            End Try
        End Function

        Private Sub SeenProcess(d As ProcessTraceData)
            Dim n = ProcessFile(d.ImageFileName)
            _names(d.ProcessID) = n
            _cache.ProcessStarted(d.ProcessID)
            Programs.Seen(d.ProcessID, n, d.CommandLine)
        End Sub

        Private Shared Function ProcessFile(image As String) As String
            If String.IsNullOrEmpty(image) Then Return ""
            Dim i As Integer = image.LastIndexOf("\"c)
            Return If(i >= 0, image.Substring(i + 1), image)
        End Function

        Private Function NameOf_(pid As Integer, fromEvent As String) As String
            If pid = 0 Then Return "System Idle"
            If pid = 4 Then Return "System"
            Dim n As String = Nothing
            If _names.TryGetValue(pid, n) AndAlso n <> "" Then Return n
            If Not String.IsNullOrEmpty(fromEvent) Then
                n = fromEvent
                If Not n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) AndAlso Not n.StartsWith("vmmem", StringComparison.OrdinalIgnoreCase) AndAlso
                   n <> "Registry" AndAlso n <> "MemCompression" Then n &= ".exe"
            Else
                Try
                    Using p = System.Diagnostics.Process.GetProcessById(pid)
                        n = p.ProcessName & ".exe"
                    End Using
                Catch
                    n = "pid " & pid
                End Try
            End If
            _names(pid) = n
            Programs.Seen(pid, n)
            Return n
        End Function

        Private Sub OnFileWrite(d As FileIOReadWriteTraceData)
            _cache.Record(d.FileName, d.ProcessID, d.TimeStamp.ToUniversalTime().Ticks)
        End Sub

        Private Sub OnDisk(d As DiskIOTraceData, isWrite As Boolean)
            Interlocked.Increment(_events)
            Dim pid As Integer = d.ProcessID
            If pid < 0 Then pid = 4
            Dim file As String = d.FileName
            Dim size As Long = d.TransferSize
            Dim ticks As Long = d.TimeStamp.ToUniversalTime().Ticks
            If isWrite Then
                If CacheAttribution.IsSystemFile(file) Then
                    ' file system bookkeeping ($LogFile, $Mft...) and the page file: Windows' own writes, even when
                    ' the thread of some program happened to trigger them
                    pid = 4
                ElseIf pid = 4 Then
                    ' a cache flush by Windows: credit it to the program that just wrote the file, while it runs
                    Dim owner As Integer = _cache.Owner(file, ticks)
                    If owner > 4 Then
                        pid = owner
                        Interlocked.Add(_cacheCredited, size)
                    End If
                End If
            End If
            Dim name As String = NameOf_(pid, If(pid = d.ProcessID, d.ProcessName, ""))
            If String.IsNullOrEmpty(file) Then file = "(disk " & d.DiskNumber & ", no file name)"
            _live.Add(pid, name, file, isWrite, size, ticks, d.ElapsedTimeMSec)
            _ledger.Add(name, If(pid > 4, Programs.PathOf(pid), ""), d.DiskNumber, isWrite, size)
            If isWrite Then
                _alerts.Add(name, size, ticks, d.DiskNumber)
                WrittenPerDisk.AddOrUpdate(d.DiskNumber, size, Function(k, v) v + size)
            End If
        End Sub

        Public Sub [Stop]()
            Dim s = _session
            _session = Nothing
            If s IsNot Nothing Then
                Try
                    s.Stop()
                Catch
                End Try
                Try
                    s.Dispose()
                Catch
                End Try
            End If
            _thread = Nothing
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            [Stop]()
        End Sub
    End Class
End Namespace
