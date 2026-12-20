Option Strict Off

Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Management
Imports System.ServiceProcess
Imports Microsoft.Win32

Namespace DiskSentry

    ''' <summary>Collects the facts for the "Reduce writes" suggestions (page file, hibernation, caches, ...).</summary>
    Public Module SystemScan

        Public Function Collect(disks As List(Of DiskInfo), topWriters As List(Of AppTotal), daysRecorded As Integer) As SystemFacts
            Dim f As New SystemFacts With {.TopWriters = topWriters, .DaysRecorded = daysRecorded}
            Dim sysLetter As String = Path.GetPathRoot(Environment.SystemDirectory).TrimEnd("\"c)
            Dim onSsd = Function(p As String) As Boolean
                            If String.IsNullOrEmpty(p) OrElse p.Length < 2 OrElse p(1) <> ":"c Then Return False
                            Dim l As String = p.Substring(0, 2).ToUpperInvariant()
                            Return disks.Any(Function(d) d.IsSsd AndAlso d.Volumes.Contains(l, StringComparer.OrdinalIgnoreCase))
                        End Function
            f.SystemOnSsd = onSsd(sysLetter)

            Try
                f.RamBytes = CLng(New Microsoft.VisualBasic.Devices.ComputerInfo().TotalPhysicalMemory)
            Catch
            End Try

            Try
                Using q As New ManagementObjectSearcher("SELECT Name, AllocatedBaseSize, CurrentUsage, PeakUsage FROM Win32_PageFileUsage")
                    For Each o As ManagementObject In q.Get()
                        Dim p As New PageFileFact With {.Path = CStr(o("Name")), .AllocatedMB = CLng(o("AllocatedBaseSize")), .CurrentUsageMB = CLng(o("CurrentUsage")), .PeakUsageMB = CLng(o("PeakUsage"))}
                        p.OnSsd = onSsd(p.Path)
                        f.PageFiles.Add(p)
                    Next
                End Using
            Catch ex As Exception
                Log.Write("Page file info failed", ex)
            End Try

            ' hibernation: hiberfil.sys exists; its size comes from the folder listing (the file itself is locked)
            Try
                Dim hf = New DirectoryInfo(sysLetter & "\").GetFiles("hiberfil.sys").FirstOrDefault()
                f.HibernationEnabled = hf IsNot Nothing
                If hf IsNot Nothing Then f.HiberfilBytes = hf.Length
            Catch
            End Try
            Try
                Using k = Registry.LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Control\Power")
                    Dim he = k?.GetValue("HibernateEnabled")
                    If he IsNot Nothing Then f.HibernationEnabled = CInt(he) <> 0 AndAlso f.HibernationEnabled
                End Using
                Using k = Registry.LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Control\Session Manager\Power")
                    Dim fs = k?.GetValue("HiberbootEnabled")
                    f.FastStartupEnabled = fs Is Nothing OrElse CInt(fs) <> 0
                End Using
            Catch
            End Try

            Try
                Using sc As New ServiceController("WSearch")
                    f.SearchServiceRunning = sc.Status = ServiceControllerStatus.Running
                    f.SearchServiceDisabled = sc.StartType = ServiceStartMode.Disabled
                End Using
            Catch
            End Try

            f.TempPath = Path.GetTempPath()
            f.TempOnSsd = onSsd(f.TempPath)
            f.TempBytes = FolderSize(f.TempPath, 4000)
            Dim hdd = disks.FirstOrDefault(Function(d) d.MediaKnown AndAlso Not d.IsSsd AndAlso d.Bus <> "USB" AndAlso d.Volumes.Count > 0)
            If hdd IsNot Nothing Then f.HddFolder = hdd.Volumes(0) & "\Temp"

            Dim local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            Dim chromium = {("Chrome", Path.Combine(local, "Google\Chrome\User Data")), ("Edge", Path.Combine(local, "Microsoft\Edge\User Data")),
                            ("Brave", Path.Combine(local, "BraveSoftware\Brave-Browser\User Data")), ("Vivaldi", Path.Combine(local, "Vivaldi\User Data")),
                            ("Opera", Path.Combine(local, "Opera Software\Opera Stable"))}
            For Each b In chromium
                Try
                    If Not Directory.Exists(b.Item2) Then Continue For
                    Dim total As Long = 0
                    For Each c In Directory.EnumerateDirectories(b.Item2, "Cache_Data", SearchOption.AllDirectories).Take(20)
                        total += FolderSize(c, 3000)
                    Next
                    For Each c In Directory.EnumerateDirectories(b.Item2, "Code Cache", SearchOption.AllDirectories).Take(20)
                        total += FolderSize(c, 3000)
                    Next
                    If total > 0 Then f.BrowserCaches.Add(New FolderFact With {.Name = b.Item1, .Path = b.Item2, .Bytes = total})
                Catch
                End Try
            Next
            Try
                Dim ff = Path.Combine(local, "Mozilla\Firefox\Profiles")
                If Directory.Exists(ff) Then
                    Dim total As Long = Directory.EnumerateDirectories(ff, "cache2", SearchOption.AllDirectories).Take(10).Sum(Function(c) FolderSize(c, 3000))
                    If total > 0 Then f.BrowserCaches.Add(New FolderFact With {.Name = "Firefox", .Path = ff, .Bytes = total})
                End If
            Catch
            End Try

            f.DeliveryCacheBytes = FolderSize(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"), 3000)

            Try
                Using q As New ManagementObjectSearcher("SELECT UsedSpace FROM Win32_ShadowStorage")
                    For Each o As ManagementObject In q.Get()
                        f.RestorePointBytes += CLng(o("UsedSpace"))
                    Next
                End Using
            Catch
            End Try
            Return f
        End Function

        ''' <summary>Size of a folder, giving up after a time limit (huge folders).</summary>
        Public Function FolderSize(folder As String, maxMs As Integer) As Long
            If String.IsNullOrEmpty(folder) OrElse Not Directory.Exists(folder) Then Return 0
            Dim sw = System.Diagnostics.Stopwatch.StartNew()
            Dim total As Long = 0
            Try
                Dim opts As New IO.EnumerationOptions With {.RecurseSubdirectories = True, .IgnoreInaccessible = True, .AttributesToSkip = FileAttributes.ReparsePoint}
                For Each fi In New DirectoryInfo(folder).EnumerateFiles("*", opts)
                    total += fi.Length
                    If sw.ElapsedMilliseconds > maxMs Then Exit For
                Next
            Catch
            End Try
            Return total
        End Function
    End Module

    ''' <summary>Start with Windows through a scheduled task (a Run key can't start an app that needs administrator rights without a prompt).</summary>
    Public Module Autostart
        Private Const TaskName As String = "DiskSentry"

        Public Function IsOn() As Boolean
            Dim r = CommandRunner.RunCmd("schtasks /Query /TN """ & TaskName & """", 15000)
            Return r.ExitCode = 0
        End Function

        Public Function SetOn(enable As Boolean) As String
            Dim r As CommandResult
            If enable Then
                Dim exe As String = Environment.ProcessPath
                ' /RL HIGHEST: runs as administrator without a UAC prompt; --tray: start hidden in the tray
                r = CommandRunner.RunCmd("schtasks /Create /F /TN """ & TaskName & """ /SC ONLOGON /RL HIGHEST /DELAY 0000:30 /TR ""\""" & exe & "\"" --tray""", 15000)
            Else
                r = CommandRunner.RunCmd("schtasks /Delete /F /TN """ & TaskName & """", 15000)
                If r.ExitCode <> 0 AndAlso Not IsOn() Then Return ""
            End If
            Return If(r.ExitCode = 0, "", r.Output)
        End Function
    End Module
End Namespace
