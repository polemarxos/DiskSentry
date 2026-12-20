Option Strict On

Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Net.Http
Imports System.Reflection
Imports System.Security.Cryptography
Imports System.Text.Json
Imports System.Threading.Tasks

Namespace DiskSentry

    Public Class UpdateInfo
        Public Property Version As Version
        Public Property Tag As String = ""
        Public Property Notes As String = ""
        Public Property PageUrl As String = ""
        Public Property ZipUrl As String = ""
        Public Property SumsUrl As String = ""
    End Class

    ''' <summary>
    ''' Self-update from GitHub Releases: compares the newest release with this version, downloads DiskSentry-win-x64.zip,
    ''' checks it against SHA256SUMS.txt from the same release, and swaps the exe after DiskSentry closes.
    ''' </summary>
    Public Module Updater

        Public Const Repo As String = "polemarxos/DiskSentry"
        Public Const ZipName As String = "DiskSentry-win-x64.zip"
        Public ReadOnly ReleasesPage As String = "https://github.com/" & Repo & "/releases"

        Public Function CurrentVersion() As Version
            Dim v = Assembly.GetExecutingAssembly().GetName().Version
            Return If(v Is Nothing, New Version(0, 0, 0), New Version(v.Major, v.Minor, Math.Max(0, v.Build)))
        End Function

        Private Function Client() As HttpClient
            Dim c As New HttpClient() With {.Timeout = TimeSpan.FromMinutes(10)}
            c.DefaultRequestHeaders.UserAgent.ParseAdd("DiskSentry/" & CurrentVersion().ToString())
            c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json")
            Return c
        End Function

        Private Function IsGithub(url As String) As Boolean
            Dim u As Uri = Nothing
            If Not Uri.TryCreate(url, UriKind.Absolute, u) OrElse u.Scheme <> Uri.UriSchemeHttps Then Return False
            Dim h As String = u.Host.ToLowerInvariant()
            Return h = "github.com" OrElse h.EndsWith(".githubusercontent.com") OrElse h = "api.github.com"
        End Function

        ''' <summary>The newest release, or Nothing when GitHub could not be reached.</summary>
        Public Async Function GetLatestAsync() As Task(Of UpdateInfo)
            Using c = Client()
                Dim json As String = Await c.GetStringAsync("https://api.github.com/repos/" & Repo & "/releases/latest")
                Using doc = JsonDocument.Parse(json)
                    Dim r = doc.RootElement
                    Dim info As New UpdateInfo With {
                        .Tag = r.GetProperty("tag_name").GetString(),
                        .Notes = If(r.TryGetProperty("body", Nothing), r.GetProperty("body").GetString(), ""),
                        .PageUrl = r.GetProperty("html_url").GetString()}
                    info.Version = UpdateLogic.ParseVersion(info.Tag)
                    For Each a In r.GetProperty("assets").EnumerateArray()
                        Dim name As String = a.GetProperty("name").GetString()
                        Dim url As String = a.GetProperty("browser_download_url").GetString()
                        If name.Equals(ZipName, StringComparison.OrdinalIgnoreCase) Then info.ZipUrl = url
                        If name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) Then info.SumsUrl = url
                    Next
                    ' only the part above "---" is shown in the app (the rest is the download hint for the web page)
                    Dim cut As Integer = If(info.Notes, "").IndexOf(vbLf & "---")
                    If cut > 0 Then info.Notes = info.Notes.Substring(0, cut).Trim()
                    Return info
                End Using
            End Using
        End Function

        ''' <summary>Downloads and checks the update; returns the path of the new exe, ready for ApplyAndRestart.</summary>
        Public Async Function DownloadAsync(info As UpdateInfo, progress As Action(Of Integer)) As Task(Of String)
            If Not IsGithub(info.ZipUrl) OrElse Not IsGithub(info.SumsUrl) Then Throw New InvalidDataException("This release has no DiskSentry download with checksums. Update from the releases page instead.")
            Dim folder As String = Path.Combine(AppSettings.ToolsFolder(), "update")
            If Directory.Exists(folder) Then Directory.Delete(folder, True)
            Directory.CreateDirectory(folder)
            Dim zip As String = Path.Combine(folder, ZipName)
            Using c = Client()
                Dim sums As String = Await c.GetStringAsync(info.SumsUrl)
                Dim expected As String = UpdateLogic.HashFromSums(sums, ZipName)
                If expected = "" Then Throw New InvalidDataException(ZipName & " is not listed in the release's checksums.")
                Using resp = Await c.GetAsync(info.ZipUrl, HttpCompletionOption.ResponseHeadersRead)
                    resp.EnsureSuccessStatusCode()
                    Dim total As Long = If(resp.Content.Headers.ContentLength, -1L)
                    Using src = Await resp.Content.ReadAsStreamAsync(), dst As New FileStream(zip, FileMode.Create, FileAccess.Write)
                        Dim buf(81919) As Byte
                        Dim done As Long = 0
                        Do
                            Dim n As Integer = Await src.ReadAsync(buf, 0, buf.Length)
                            If n <= 0 Then Exit Do
                            Await dst.WriteAsync(buf, 0, n)
                            done += n
                            If total > 0 AndAlso progress IsNot Nothing Then progress(CInt(done * 100 \ total))
                        Loop
                    End Using
                End Using
                Dim actual As String
                Using fs = File.OpenRead(zip)
                    actual = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant()
                End Using
                If actual <> expected Then
                    File.Delete(zip)
                    Throw New InvalidDataException("The download does not match the checksum published with the release, so it was deleted.")
                End If
            End Using
            Using z = ZipFile.OpenRead(zip)
                For Each e In z.Entries
                    If e.Name.Equals("DiskSentry.exe", StringComparison.OrdinalIgnoreCase) Then
                        Dim exe As String = Path.Combine(folder, "DiskSentry.new.exe")
                        e.ExtractToFile(exe, True)
                        Return exe
                    End If
                Next
            End Using
            Throw New InvalidDataException("DiskSentry.exe was not found in the download.")
        End Function

        ''' <summary>After DiskSentry exits: replace the exe (retrying while it is still locked) and start the new one.</summary>
        Public Sub ApplyAndRestart(newExe As String)
            Dim sys As String = Environment.SystemDirectory
            Dim lines As String() = {
                "@echo off",
                "set /a n=0",
                ":retry",
                """%CS_PING%"" -n 3 127.0.0.1 >nul",
                "move /y ""%CS_NEW%"" ""%CS_CUR%"" >nul 2>&1 && goto ok",
                "set /a n+=1",
                "if %n% lss 30 goto retry",
                ":ok",
                "start """" ""%CS_CUR%"""}
            Dim script As String = Path.Combine(Path.GetDirectoryName(newExe), "swap.cmd")
            File.WriteAllLines(script, lines, Text.Encoding.ASCII)
            Dim psi As New ProcessStartInfo(Path.Combine(sys, "cmd.exe"), "/d /c """ & script & """") With {
                .CreateNoWindow = True, .UseShellExecute = False, .WorkingDirectory = sys}
            ' paths go in environment variables: a .cmd file is read in the OEM code page and would break non-ASCII folder names
            psi.Environment("CS_PING") = Path.Combine(sys, "ping.exe")
            psi.Environment("CS_NEW") = newExe
            psi.Environment("CS_CUR") = Environment.ProcessPath
            Process.Start(psi)
        End Sub
    End Module
End Namespace
