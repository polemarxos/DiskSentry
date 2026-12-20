Option Strict On

Imports System.Runtime.InteropServices
Imports System.Threading
Imports System.Windows.Forms

' every DllImport of this program looks only in the Windows system folder
<Assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)>

Namespace DiskSentry
    Public Module Program

        <STAThread>
        Public Sub Main(args As String())
            Dim createdNew As Boolean = False
            Using mtx As New Mutex(True, "Global\DiskSentry_SingleInstance", createdNew)
                If Not createdNew Then
                    ' ask the running copy to show its window
                    Try
                        Using ev = EventWaitHandle.OpenExisting("Global\DiskSentry_Show")
                            ev.Set()
                        End Using
                    Catch
                        MessageBox.Show("DiskSentry is already running (look for its icon in the tray).", "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Information)
                    End Try
                    Return
                End If
                Try
                    IO.Directory.SetCurrentDirectory(IO.Path.GetDirectoryName(Environment.ProcessPath))
                Catch
                End Try
                Text.Encoding.RegisterProvider(Text.CodePagesEncodingProvider.Instance)
                Application.SetHighDpiMode(HighDpiMode.SystemAware)
                Application.EnableVisualStyles()
                Application.SetCompatibleTextRenderingDefault(False)
                AddHandler Application.ThreadException, Sub(s, e)
                                                            Log.Write("Unhandled error", e.Exception)
                                                            MessageBox.Show("Something went wrong: " & e.Exception.Message & vbCrLf & vbCrLf & "Details are in " & IO.Path.Combine(AppSettings.DataFolder(), "app.log"),
                                                                            "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                                                        End Sub
                AddHandler AppDomain.CurrentDomain.UnhandledException, Sub(s, e) Log.Write("Unhandled error (background)", TryCast(e.ExceptionObject, Exception))
                UiTheme.SetMode(CType(AppSettings.Load().Theme, ThemeMode))
                ' --theme dark|light (used by the self-test to check both looks)
                Dim t As Integer = Array.FindIndex(args, Function(a) a.Equals("--theme", StringComparison.OrdinalIgnoreCase))
                If t >= 0 AndAlso t + 1 < args.Length Then UiTheme.SetMode(If(args(t + 1).Equals("dark", StringComparison.OrdinalIgnoreCase), ThemeMode.Dark, ThemeMode.Light))
                Dim form As New MainForm()
                ' --tray: started with Windows, stay in the tray
                form.StartInTray = Array.Exists(args, Function(a) a.Equals("--tray", StringComparison.OrdinalIgnoreCase))
                ' --selftest <folder>: used by the CI screenshot workflow
                Dim i As Integer = Array.FindIndex(args, Function(a) a.Equals("--selftest", StringComparison.OrdinalIgnoreCase))
                If i >= 0 AndAlso i + 1 < args.Length Then form.SelfTestDir = IO.Path.GetFullPath(args(i + 1))
                Application.Run(form)
            End Using
        End Sub
    End Module
End Namespace
