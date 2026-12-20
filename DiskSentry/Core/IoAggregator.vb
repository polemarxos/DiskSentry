Option Strict On

Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Text

Namespace DiskSentry

    ''' <summary>One line of the Live activity table: a file used by a process (or a whole process when grouped).</summary>
    Public Class IoRow
        Public Property Pid As Integer
        Public Property Process As String = ""
        Public Property File As String = ""
        Public Property ReadPerSec As Double
        Public Property WritePerSec As Double
        Public Property TotalRead As Long
        Public Property TotalWrite As Long
        Public Property Operations As Long
        Public Property AvgResponseMs As Double
        Public Property LastSeen As DateTime
        Public Property FileCount As Integer = 1
    End Class

    ''' <summary>
    ''' Collects disk/file reads and writes (from the kernel trace, on a background thread) and gives the UI a table of
    ''' who reads and writes what: per-second rates over the last few seconds, totals, and response times.
    ''' </summary>
    Public Class IoAggregator

        Public Const WindowSeconds As Integer = 5

        Private Class Entry
            Public Pid As Integer
            Public Process As String = ""
            Public File As String = ""
            Public ReadOnly SecStamp(WindowSeconds - 1) As Long
            Public ReadOnly SecRead(WindowSeconds - 1) As Long
            Public ReadOnly SecWrite(WindowSeconds - 1) As Long
            Public TotalRead As Long
            Public TotalWrite As Long
            Public Ops As Long
            Public RespSum As Double
            Public RespCount As Long
            Public LastTicks As Long
            Public RecRead As Long      ' what the recording already wrote
            Public RecWrite As Long
        End Class

        Private ReadOnly _lock As New Object()
        Private ReadOnly _map As New Dictionary(Of String, Entry)(StringComparer.OrdinalIgnoreCase)

        ''' <summary>Rows with no activity for this long are dropped from the table.</summary>
        Public Property ForgetAfterSeconds As Integer = 120

        Public Sub Add(pid As Integer, process As String, file As String, isWrite As Boolean, bytes As Long, whenUtcTicks As Long, Optional responseMs As Double = -1)
            If bytes < 0 Then bytes = 0
            Dim key As String = pid.ToString(CultureInfo.InvariantCulture) & "|" & file
            Dim sec As Long = whenUtcTicks \ TimeSpan.TicksPerSecond
            SyncLock _lock
                Dim e As Entry = Nothing
                If Not _map.TryGetValue(key, e) Then
                    e = New Entry With {.Pid = pid, .Process = If(process, ""), .File = If(file, "")}
                    _map(key) = e
                ElseIf e.Process = "" AndAlso Not String.IsNullOrEmpty(process) Then
                    e.Process = process
                End If
                Dim i As Integer = CInt(sec Mod WindowSeconds)
                If e.SecStamp(i) <> sec Then
                    e.SecStamp(i) = sec
                    e.SecRead(i) = 0
                    e.SecWrite(i) = 0
                End If
                If isWrite Then
                    e.SecWrite(i) += bytes
                    e.TotalWrite += bytes
                Else
                    e.SecRead(i) += bytes
                    e.TotalRead += bytes
                End If
                e.Ops += 1
                If responseMs >= 0 Then
                    e.RespSum += responseMs
                    e.RespCount += 1
                End If
                If whenUtcTicks > e.LastTicks Then e.LastTicks = whenUtcTicks
            End SyncLock
        End Sub

        Public Sub Clear()
            SyncLock _lock
                _map.Clear()
            End SyncLock
        End Sub

        Public ReadOnly Property Count As Integer
            Get
                SyncLock _lock
                    Return _map.Count
                End SyncLock
            End Get
        End Property

        ''' <summary>The table to show. byProcess sums all files of a process into one row. filter matches process or file (case-insensitive).</summary>
        Public Function Snapshot(nowUtcTicks As Long, byProcess As Boolean, filter As String) As List(Of IoRow)
            Dim nowSec As Long = nowUtcTicks \ TimeSpan.TicksPerSecond
            Dim forgetTicks As Long = CLng(ForgetAfterSeconds) * TimeSpan.TicksPerSecond
            Dim rows As New List(Of IoRow)
            SyncLock _lock
                Dim stale As New List(Of String)
                For Each kv In _map
                    Dim e = kv.Value
                    If nowUtcTicks - e.LastTicks > forgetTicks Then stale.Add(kv.Key) : Continue For
                    Dim r As Long = 0, w As Long = 0
                    For i As Integer = 0 To WindowSeconds - 1
                        ' the current second is still filling up, so the rate uses the last full seconds
                        If e.SecStamp(i) < nowSec AndAlso e.SecStamp(i) >= nowSec - WindowSeconds Then
                            r += e.SecRead(i)
                            w += e.SecWrite(i)
                        End If
                    Next
                    rows.Add(New IoRow With {.Pid = e.Pid, .Process = e.Process, .File = e.File,
                                             .ReadPerSec = r / CDbl(WindowSeconds), .WritePerSec = w / CDbl(WindowSeconds),
                                             .TotalRead = e.TotalRead, .TotalWrite = e.TotalWrite, .Operations = e.Ops,
                                             .AvgResponseMs = If(e.RespCount > 0, e.RespSum / e.RespCount, -1),
                                             .LastSeen = New DateTime(e.LastTicks, DateTimeKind.Utc).ToLocalTime()})
                Next
                For Each k In stale
                    _map.Remove(k)
                Next
            End SyncLock

            If Not String.IsNullOrWhiteSpace(filter) Then
                Dim f As String = filter.Trim()
                rows = rows.Where(Function(x) x.Process.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                                              x.File.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                                              x.Pid.ToString(CultureInfo.InvariantCulture) = f).ToList()
            End If

            If byProcess Then
                rows = rows.GroupBy(Function(x) x.Pid).Select(Function(g)
                                                                  Dim withResp = g.Where(Function(x) x.AvgResponseMs >= 0).ToList()
                                                                  Return New IoRow With {
                                                                      .Pid = g.Key, .Process = g.Select(Function(x) x.Process).FirstOrDefault(Function(p) p <> ""),
                                                                      .File = g.Count() & " file(s)", .FileCount = g.Count(),
                                                                      .ReadPerSec = g.Sum(Function(x) x.ReadPerSec), .WritePerSec = g.Sum(Function(x) x.WritePerSec),
                                                                      .TotalRead = g.Sum(Function(x) x.TotalRead), .TotalWrite = g.Sum(Function(x) x.TotalWrite),
                                                                      .Operations = g.Sum(Function(x) x.Operations),
                                                                      .AvgResponseMs = If(withResp.Count > 0, withResp.Average(Function(x) x.AvgResponseMs), -1),
                                                                      .LastSeen = g.Max(Function(x) x.LastSeen)}
                                                              End Function).ToList()
                For Each r In rows
                    If r.Process Is Nothing Then r.Process = ""
                Next
            End If
            Return rows
        End Function

        ''' <summary>
        ''' For the recording: what was read and written since the last call, one CSV line per file with activity.
        ''' Columns: time, pid, process, file, bytes read, bytes written.
        ''' </summary>
        Public Function TakeRecordingLines(localTime As DateTime) As List(Of String)
            Dim lines As New List(Of String)
            Dim stamp As String = localTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            SyncLock _lock
                For Each e In _map.Values
                    Dim dr As Long = e.TotalRead - e.RecRead
                    Dim dw As Long = e.TotalWrite - e.RecWrite
                    If dr = 0 AndAlso dw = 0 Then Continue For
                    e.RecRead = e.TotalRead
                    e.RecWrite = e.TotalWrite
                    lines.Add(String.Join(",", {stamp, e.Pid.ToString(CultureInfo.InvariantCulture), Csv(e.Process), Csv(e.File),
                                                dr.ToString(CultureInfo.InvariantCulture), dw.ToString(CultureInfo.InvariantCulture)}))
                Next
            End SyncLock
            Return lines
        End Function

        ''' <summary>Marks everything so far as already recorded (when a recording starts).</summary>
        Public Sub StartRecordingFromNow()
            SyncLock _lock
                For Each e In _map.Values
                    e.RecRead = e.TotalRead
                    e.RecWrite = e.TotalWrite
                Next
            End SyncLock
        End Sub

        Public Const RecordingHeader As String = "time,pid,process,file,bytes_read,bytes_written"

        Public Shared Function Csv(s As String) As String
            If s Is Nothing Then Return ""
            ' a leading = + - @ would make spreadsheet apps run it as a formula
            Dim t As String = s
            If t.Length > 0 AndAlso "=+-@".IndexOf(t(0)) >= 0 Then t = "'" & t
            If t.IndexOfAny({","c, """"c, ChrW(13), ChrW(10)}) >= 0 OrElse t <> s Then Return """" & t.Replace("""", """""") & """"
            Return t
        End Function

        Public Shared Function FormatRate(bytesPerSec As Double) As String
            If bytesPerSec <= 0 Then Return ""
            Return FormatBytes(CLng(Math.Round(bytesPerSec))) & "/s"
        End Function

        Public Shared Function FormatBytes(n As Long) As String
            If n < 1024 Then Return n.ToString(CultureInfo.InvariantCulture) & " B"
            Dim units = New String() {"KB", "MB", "GB", "TB"}
            Dim v As Double = n
            Dim i As Integer = -1
            Do
                v /= 1024.0
                i += 1
            Loop While v >= 1024.0 AndAlso i < units.Length - 1
            Return v.ToString(If(v >= 100, "0", If(v >= 10, "0.0", "0.00")), CultureInfo.InvariantCulture) & " " & units(i)
        End Function
    End Class
End Namespace
