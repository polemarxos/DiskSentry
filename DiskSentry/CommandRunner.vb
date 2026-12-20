Option Strict On

Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks

Namespace DiskSentry

    Public Class CommandResult
        Public Property ExitCode As Integer = -1
        Public Property Output As String = ""
        Public Property Cancelled As Boolean
    End Class

    ''' <summary>Runs console tools (chkdsk, defrag, smartctl, powercfg...) hidden, collecting their output line by line.</summary>
    Public Module CommandRunner

        Public Function Sys32(file As String) As String
            Return Path.Combine(Environment.SystemDirectory, file)
        End Function

        ''' <summary>Console tools print in the OEM code page (e.g. 737 Greek, 437 English).</summary>
        Private Function OemEncoding() As Encoding
            Try
                Return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
            Catch
                Return Encoding.Default
            End Try
        End Function

        Public Async Function RunAsync(file As String, args As String, onLine As Action(Of String), ct As CancellationToken,
                                       Optional stdinText As String = Nothing, Optional utf8 As Boolean = False) As Task(Of CommandResult)
            Dim res As New CommandResult()
            Dim sb As New StringBuilder()
            Dim enc As Encoding = If(utf8, New UTF8Encoding(False), OemEncoding())
            Dim psi As New ProcessStartInfo(file, args) With {
                .UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True, .RedirectStandardError = True,
                .RedirectStandardInput = True, .StandardOutputEncoding = enc, .StandardErrorEncoding = enc,
                .WorkingDirectory = Environment.SystemDirectory}
            Using p As New Process With {.StartInfo = psi, .EnableRaisingEvents = True}
                Dim gotLine = Sub(s As Object, e As DataReceivedEventArgs)
                                  If e.Data Is Nothing Then Return
                                  ' chkdsk redraws its progress line with carriage returns: keep the last part
                                  Dim line As String = e.Data
                                  Dim cr As Integer = line.LastIndexOf(ChrW(13))
                                  If cr >= 0 Then line = line.Substring(cr + 1)
                                  SyncLock sb
                                      sb.AppendLine(line)
                                  End SyncLock
                                  If onLine IsNot Nothing Then onLine(line)
                              End Sub
                AddHandler p.OutputDataReceived, gotLine
                AddHandler p.ErrorDataReceived, gotLine
                p.Start()
                p.BeginOutputReadLine()
                p.BeginErrorReadLine()
                Try
                    If stdinText IsNot Nothing Then p.StandardInput.Write(stdinText)
                    p.StandardInput.Close()
                Catch
                End Try
                Try
                    Await p.WaitForExitAsync(ct)
                Catch ex As OperationCanceledException
                    res.Cancelled = True
                    Try
                        p.Kill(True)
                    Catch
                    End Try
                End Try
                If Not res.Cancelled Then
                    p.WaitForExit()      ' flushes the remaining output events
                    res.ExitCode = p.ExitCode
                End If
            End Using
            SyncLock sb
                res.Output = sb.ToString()
            End SyncLock
            Return res
        End Function

        ''' <summary>Runs a short command line through cmd (used by the "Reduce writes" fixes).</summary>
        Public Function RunCmd(commandLine As String, Optional timeoutMs As Integer = 60000) As CommandResult
            Dim res As New CommandResult()
            Dim psi As New ProcessStartInfo(Sys32("cmd.exe"), "/d /c " & commandLine) With {
                .UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True, .RedirectStandardError = True,
                .StandardOutputEncoding = OemEncoding(), .StandardErrorEncoding = OemEncoding(), .WorkingDirectory = Environment.SystemDirectory}
            Using p = Process.Start(psi)
                Dim errTask = p.StandardError.ReadToEndAsync()
                Dim out As String = p.StandardOutput.ReadToEnd()
                If Not p.WaitForExit(timeoutMs) Then
                    Try
                        p.Kill(True)
                    Catch
                    End Try
                    res.Output = out & "(timed out)"
                    Return res
                End If
                res.ExitCode = p.ExitCode
                res.Output = (out & errTask.Result).Trim()
            End Using
            Return res
        End Function
    End Module
End Namespace
