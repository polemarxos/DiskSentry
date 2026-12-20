Option Strict On

Imports System.Collections.Concurrent
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks

Namespace DiskSentry

    ''' <summary>
    ''' Program paths (by process ID) and publishers (by path) for the Live activity page. Paths are looked up when a
    ''' process is first seen, so they are still known after it exits. Publishers need a signature check, which is slow,
    ''' so they are worked out in the background and show up a moment later.
    ''' </summary>
    Public Class ProgramInfoCache

        <DllImport("kernel32.dll", SetLastError:=True)>
        Private Shared Function OpenProcess(access As Integer, inherit As Boolean, pid As Integer) As IntPtr
        End Function

        <DllImport("kernel32.dll", SetLastError:=True, CharSet:=CharSet.Unicode)>
        Private Shared Function QueryFullProcessImageName(h As IntPtr, flags As Integer, sb As StringBuilder, ByRef size As Integer) As Boolean
        End Function

        <DllImport("kernel32.dll")>
        Private Shared Function CloseHandle(h As IntPtr) As Boolean
        End Function

        Private Const PROCESS_QUERY_LIMITED_INFORMATION As Integer = &H1000

        Private Class Entry
            Public Name As String = ""
            Public Path As String = ""
        End Class

        Private ReadOnly _byPid As New ConcurrentDictionary(Of Integer, Entry)
        Private ReadOnly _publisher As New ConcurrentDictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _gate As New SemaphoreSlim(2)
        Private ReadOnly _windir As String = Environment.GetFolderPath(Environment.SpecialFolder.Windows)

        ''' <summary>Records a process (from the trace's process start events). commandLine is used if the process is gone.</summary>
        Public Sub Seen(pid As Integer, name As String, Optional commandLine As String = "")
            If pid <= 4 Then Return
            Dim e As Entry = Nothing
            ' a process ID can be reused by a new program: start again when the name changes
            If _byPid.TryGetValue(pid, e) AndAlso e.Path <> "" AndAlso
               (String.IsNullOrEmpty(name) OrElse IO.Path.GetFileName(e.Path).Equals(name, StringComparison.OrdinalIgnoreCase)) Then Return
            Dim path As String = QueryPath(pid)
            If path = "" Then path = ProgramRules.PathFromCommandLine(commandLine)
            If path <> "" AndAlso Not IO.Path.IsPathRooted(path) Then path = ""
            _byPid(pid) = New Entry With {.Name = If(name, ""), .Path = path}
            If path <> "" Then StartPublisher(path)
        End Sub

        Private Shared Function QueryPath(pid As Integer) As String
            Dim h As IntPtr = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, pid)
            If h = IntPtr.Zero Then Return ""
            Try
                Dim sb As New StringBuilder(1024)
                Dim size As Integer = sb.Capacity
                If QueryFullProcessImageName(h, 0, sb, size) Then Return sb.ToString(0, size)
                Return ""
            Finally
                CloseHandle(h)
            End Try
        End Function

        Public Function PathOf(pid As Integer) As String
            If pid = 4 Then Return IO.Path.Combine(Environment.SystemDirectory, "ntoskrnl.exe")
            Dim e As Entry = Nothing
            Return If(_byPid.TryGetValue(pid, e), e.Path, "")
        End Function

        ''' <summary>"Microsoft Corporation", another publisher, "Not signed", or "" while it is still being checked.</summary>
        Public Function PublisherOf(path As String) As String
            If String.IsNullOrEmpty(path) Then Return ""
            Dim p As String = Nothing
            If _publisher.TryGetValue(path, p) Then Return If(p, "")
            StartPublisher(path)
            Return ""
        End Function

        Public Function IsMicrosoft(pid As Integer, name As String) As Boolean
            Dim path As String = PathOf(pid)
            Return ProgramRules.IsMicrosoft(pid, name, path, PublisherOf(path), _windir)
        End Function

        Private Sub StartPublisher(path As String)
            If Not _publisher.TryAdd(path, Nothing) Then Return
            Task.Run(Async Function()
                         Await _gate.WaitAsync()
                         Try
                             Dim pub As String
                             If path.StartsWith(_windir.TrimEnd("\"c) & "\", StringComparison.OrdinalIgnoreCase) AndAlso Not Signature.HasEmbeddedSignature(path) Then
                                 ' Windows' own files are signed through Windows' catalogs, not inside the file
                                 pub = "Windows (in the Windows folder)"
                             Else
                                 pub = Signature.Publisher(path)
                                 If pub = "" Then pub = "Not signed"
                             End If
                             _publisher(path) = pub
                         Catch ex As Exception
                             Log.Write("Publisher check failed for " & path, ex)
                             _publisher(path) = "Unknown"
                         Finally
                             _gate.Release()
                         End Try
                     End Function)
        End Sub
    End Class
End Namespace
