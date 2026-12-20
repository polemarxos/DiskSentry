Option Strict On

Imports System.IO
Imports System.Linq
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json
Imports System.Threading
Imports System.Threading.Tasks

Namespace DiskSentry

    ''' <summary>
    ''' smartctl (from smartmontools, free and open source) reads the full SMART data that Windows doesn't show.
    ''' It is downloaded from the official smartmontools GitHub releases into tools\smartmontools next to DiskSentry.exe.
    ''' </summary>
    Public Module SmartTool

        Public Const ReleasesApi As String = "https://api.github.com/repos/smartmontools/smartmontools/releases/latest"

        Public Function Folder() As String
            Return Path.Combine(AppSettings.ToolsFolder(), "smartmontools")
        End Function

        ''' <summary>Path of smartctl.exe: ours in tools, or an installed smartmontools. "" when there is none.</summary>
        Public Function Find() As String
            Try
                If Directory.Exists(Folder()) Then
                    Dim all = Directory.GetFiles(Folder(), "smartctl.exe", SearchOption.AllDirectories)
                    ' the installer has 64-bit (bin) and 32-bit (bin32) copies
                    Dim best = all.OrderBy(Function(p) If(Path.GetFileName(Path.GetDirectoryName(p)).EndsWith("32", StringComparison.Ordinal), 1, 0)).FirstOrDefault()
                    If best IsNot Nothing Then Return best
                End If
            Catch
            End Try
            For Each pf In {Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)}
                If pf = "" Then Continue For
                Dim p = Path.Combine(pf, "smartmontools", "bin", "smartctl.exe")
                If File.Exists(p) Then Return p
            Next
            Return ""
        End Function

        Private Function Find7Zip() As String
            For Each p In {Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe"),
                           Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "7-Zip", "7z.exe"),
                           Path.Combine(AppSettings.ToolsFolder(), "7-Zip", "7z.exe")}
                If File.Exists(p) Then Return p
            Next
            Return ""
        End Function

        Public ReadOnly Property Has7Zip As Boolean
            Get
                Return Find7Zip() <> ""
            End Get
        End Property

        ''' <summary>
        ''' Downloads the newest smartmontools for Windows and unpacks smartctl into the tools folder. With 7-Zip installed the
        ''' installer is only unpacked; without it the official installer runs silently into the tools folder (it then also
        ''' appears in Apps &amp; features, where it can be removed).
        ''' </summary>
        Public Async Function DownloadAsync(status As Action(Of String), ct As CancellationToken) As Task(Of String)
            Using c As New HttpClient() With {.Timeout = TimeSpan.FromMinutes(5)}
                c.DefaultRequestHeaders.UserAgent.ParseAdd("DiskSentry/" & Updater.CurrentVersion().ToString())
                c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json")
                status("Looking up the newest smartmontools...")
                Dim url As String = "", digest As String = "", name As String = ""
                Using doc = JsonDocument.Parse(Await c.GetStringAsync(ReleasesApi, ct))
                    For Each a In doc.RootElement.GetProperty("assets").EnumerateArray()
                        Dim n = a.GetProperty("name").GetString()
                        If n IsNot Nothing AndAlso n.EndsWith("win32-setup.exe", StringComparison.OrdinalIgnoreCase) Then
                            name = n
                            url = a.GetProperty("browser_download_url").GetString()
                            Dim d As JsonElement
                            If a.TryGetProperty("digest", d) AndAlso d.ValueKind = JsonValueKind.String Then digest = d.GetString()
                            Exit For
                        End If
                    Next
                End Using
                If url = "" OrElse Not url.StartsWith("https://github.com/smartmontools/", StringComparison.OrdinalIgnoreCase) Then
                    Throw New InvalidDataException("The smartmontools release has no Windows download.")
                End If

                Dim dl As String = Path.Combine(AppSettings.ToolsFolder(), "downloads")
                Directory.CreateDirectory(dl)
                Dim setup As String = Path.Combine(dl, Path.GetFileName(name))
                status("Downloading " & name & "...")
                Dim bytes = Await c.GetByteArrayAsync(url, ct)
                File.WriteAllBytes(setup, bytes)

                ' check the download: GitHub's SHA-256 of the file and/or the installer's code signature
                Dim hashOk As Boolean = False
                If digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) Then
                    Dim got As String = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()
                    If Not got.Equals(digest.Substring(7), StringComparison.OrdinalIgnoreCase) Then
                        File.Delete(setup)
                        Throw New InvalidDataException("The download is damaged (checksum mismatch). Try again.")
                    End If
                    hashOk = True
                End If
                Dim signed As Boolean = Signature.IsValid(setup)
                If Not hashOk AndAlso Not signed Then
                    File.Delete(setup)
                    Throw New InvalidDataException("The download could not be verified (no checksum and no valid signature), so it was not used.")
                End If
                Log.Write("smartmontools " & name & " downloaded; checksum " & If(hashOk, "OK", "not given") & ", signed " & signed & If(signed, " by " & Signature.Signer(setup), ""))

                Dim target As String = Folder()
                Directory.CreateDirectory(target)
                Dim sevenZip = Find7Zip()
                If sevenZip <> "" Then
                    status("Unpacking smartctl...")
                    Dim r = Await CommandRunner.RunAsync(sevenZip, "x -y -o""" & target & """ """ & setup & """", Nothing, ct)
                    If r.ExitCode <> 0 Then Log.Write("7-Zip exit " & r.ExitCode & ": " & r.Output)
                Else
                    status("Installing smartctl into the tools folder...")
                    ' NSIS: /S silent, /D= target (must be last, no quotes)
                    Dim r = Await CommandRunner.RunAsync(setup, "/S /D=" & target, Nothing, ct)
                    If r.ExitCode <> 0 Then Log.Write("smartmontools installer exit " & r.ExitCode)
                End If
                Try
                    File.Delete(setup)
                Catch
                End Try
                Dim exe = Find()
                If exe = "" Then Throw New FileNotFoundException("smartctl.exe was not found after unpacking.")
                status("smartctl is ready.")
                Return exe
            End Using
        End Function

        ''' <summary>Runs smartctl for one physical disk and returns its JSON ("" when smartctl isn't there).</summary>
        Public Async Function ReadAsync(diskNumber As Integer, deviceType As String, ct As CancellationToken) As Task(Of String)
            Dim exe = Find()
            If exe = "" Then Return ""
            Dim args As String = "-j -a -l selftest " & If(deviceType <> "", "-d " & deviceType & " ", "") & "/dev/pd" & diskNumber
            Dim r = Await CommandRunner.RunAsync(exe, args, Nothing, ct, utf8:=True)
            Return r.Output
        End Function

        ''' <summary>Starts a short or long self-test inside the disk (the disk runs it in the background).</summary>
        Public Async Function StartSelfTestAsync(diskNumber As Integer, deviceType As String, longTest As Boolean, ct As CancellationToken) As Task(Of CommandResult)
            Dim exe = Find()
            If exe = "" Then Return New CommandResult With {.Output = "smartctl is not installed."}
            Return Await CommandRunner.RunAsync(exe, "-t " & If(longTest, "long", "short") & " " & If(deviceType <> "", "-d " & deviceType & " ", "") & "/dev/pd" & diskNumber, Nothing, ct, utf8:=True)
        End Function
    End Module
End Namespace
