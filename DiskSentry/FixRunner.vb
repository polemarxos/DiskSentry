Option Strict On

Imports System.Diagnostics
Imports System.IO

Namespace DiskSentry

    ''' <summary>Opens settings pages, folders and web pages.</summary>
    Public Module FixRunner

        Private Sub Shell(target As String, Optional args As String = "")
            Dim psi As New ProcessStartInfo(target) With {.UseShellExecute = True}
            If args <> "" Then psi.Arguments = args
            Process.Start(psi)
        End Sub

        ''' <summary>
        ''' Opens what a suggestion points to: "ms-settings:..." pages, "program.exe|arguments" from System32, a folder,
        ''' or a program file (shown selected in Explorer).
        ''' </summary>
        Public Sub Open(target As String)
            If String.IsNullOrWhiteSpace(target) Then Return
            Try
                If target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) Then
                    Shell(target)
                ElseIf target.Contains("|"c) Then
                    Dim parts = target.Split("|"c)
                    Shell(CommandRunner.Sys32(parts(0)), parts(1))
                ElseIf Directory.Exists(target) Then
                    OpenFolder(target)
                ElseIf Path.IsPathRooted(target) AndAlso File.Exists(target) Then
                    ShowInExplorer(target)
                ElseIf Not target.Contains("\"c) AndAlso File.Exists(CommandRunner.Sys32(target)) Then
                    Shell(CommandRunner.Sys32(target))
                End If
            Catch ex As Exception
                Log.Write("Could not open " & target, ex)
            End Try
        End Sub

        Public Sub OpenUrl(url As String)
            Try
                If url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) Then Shell(url)
            Catch ex As Exception
                Log.Write("Could not open " & url, ex)
            End Try
        End Sub

        Public Sub OpenFolder(folder As String)
            Try
                Directory.CreateDirectory(folder)
                Process.Start(New ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), """" & folder & """") With {.UseShellExecute = False})
            Catch ex As Exception
                Log.Write("Could not open " & folder, ex)
            End Try
        End Sub

        Public Sub ShowInExplorer(file As String)
            Try
                Process.Start(New ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,""" & file & """") With {.UseShellExecute = False})
            Catch ex As Exception
                Log.Write("Could not show " & file, ex)
            End Try
        End Sub
    End Module
End Namespace
