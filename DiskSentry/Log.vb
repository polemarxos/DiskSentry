Imports System.IO

Namespace DiskSentry

    ''' <summary>Tiny file logger: %AppData%\DiskSentry\app.log (rotated at 2 MB).</summary>
    Public Module Log
        Private ReadOnly _lock As New Object()

        Public Function LogFolder() As String
            Return AppSettings.DataFolder()
        End Function

        Public Sub Write(message As String, Optional ex As Exception = Nothing)
            Try
                SyncLock _lock
                    Directory.CreateDirectory(AppSettings.DataFolder())
                    Dim f As String = Path.Combine(AppSettings.DataFolder(), "app.log")
                    If File.Exists(f) AndAlso New FileInfo(f).Length > 2L * 1024 * 1024 Then
                        File.Copy(f, f & ".old", True)
                        File.Delete(f)
                    End If
                    Dim line As String = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & "  " & message
                    If ex IsNot Nothing Then line &= "  [" & ex.GetType().Name & " 0x" & ex.HResult.ToString("X8") & ": " & ex.Message.Trim() & "]"
                    File.AppendAllText(f, line & vbCrLf)
                End SyncLock
            Catch
                ' logging must never throw
            End Try
        End Sub
    End Module
End Namespace
