Option Strict On

Imports System.Text.RegularExpressions

Namespace DiskSentry

    ''' <summary>How programs are named and sorted on the Live activity page (no Windows APIs, so it can be tested).</summary>
    Public Module ProgramRules

        ''' <summary>Processes that are part of Windows itself and have no normal program file.</summary>
        Private ReadOnly WindowsProcesses As String() = {"system", "system idle", "registry", "memory compression", "secure system", "memcompression", "vmmem"}

        Private ReadOnly NoName As New Regex("^\(disk (\d+), no file name\)$", RegexOptions.Compiled)

        ''' <summary>The name shown in the Program column ("System" becomes "System (Windows)").</summary>
        Public Function DisplayName(name As String, pid As Integer) As String
            If pid = 4 OrElse String.Equals(name, "System", StringComparison.OrdinalIgnoreCase) Then Return "System (Windows)"
            If pid = 0 Then Return "System Idle (Windows)"
            Return If(name, "")
        End Function

        ''' <summary>The text shown in the File column; rows without a file name get an explanation.</summary>
        Public Function DisplayFile(file As String) As String
            Dim m = NoName.Match(If(file, ""))
            If m.Success Then Return "(no file name - file system data on disk " & m.Groups(1).Value & ", or a file opened before Start)"
            Return If(file, "")
        End Function

        ''' <summary>
        ''' True for Windows and Microsoft programs: Windows' own processes, programs in the Windows folder (only
        ''' administrators and Windows itself can change files there), and programs whose valid signature is Microsoft's.
        ''' </summary>
        Public Function IsMicrosoft(pid As Integer, name As String, path As String, publisher As String, windowsDir As String) As Boolean
            If pid = 0 OrElse pid = 4 Then Return True
            Dim n As String = If(name, "").ToLowerInvariant()
            If n.EndsWith(".exe") Then n = n.Substring(0, n.Length - 4)
            If String.IsNullOrEmpty(path) AndAlso Array.IndexOf(WindowsProcesses, n) >= 0 Then Return True
            If Not String.IsNullOrEmpty(path) AndAlso Not String.IsNullOrEmpty(windowsDir) Then
                Dim w As String = windowsDir.TrimEnd("\"c) & "\"
                If path.StartsWith(w, StringComparison.OrdinalIgnoreCase) Then Return True
            End If
            Return If(publisher, "").StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase)
        End Function

        ''' <summary>The program path at the start of a command line ("C:\x\a.exe" -flag or C:\x\a.exe -flag).</summary>
        Public Function PathFromCommandLine(cmd As String) As String
            If String.IsNullOrWhiteSpace(cmd) Then Return ""
            Dim c As String = cmd.Trim()
            If c.StartsWith("""") Then
                Dim e As Integer = c.IndexOf(""""c, 1)
                Return If(e > 1, c.Substring(1, e - 1), "")
            End If
            Dim i As Integer = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase)
            If i > 0 Then Return c.Substring(0, i + 4)
            Dim sp As Integer = c.IndexOf(" "c)
            Return If(sp > 0, c.Substring(0, sp), c)
        End Function

        ''' <summary>The organization in a certificate subject ("CN=Microsoft Windows, O=Microsoft Corporation, ..." gives "Microsoft Corporation").</summary>
        Public Function OrganizationOf(subject As String) As String
            If String.IsNullOrEmpty(subject) Then Return ""
            Dim m = Regex.Match(subject, "(?:^|,\s*)O=(""[^""]+""|[^,]+)")
            If m.Success Then Return m.Groups(1).Value.Trim(""""c, " "c)
            m = Regex.Match(subject, "(?:^|,\s*)CN=(""[^""]+""|[^,]+)")
            Return If(m.Success, m.Groups(1).Value.Trim(""""c, " "c), "")
        End Function
    End Module
End Namespace
