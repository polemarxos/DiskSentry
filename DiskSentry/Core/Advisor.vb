Option Strict On

Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq

Namespace DiskSentry

    Public Class PageFileFact
        Public Property Path As String = ""
        Public Property AllocatedMB As Long
        Public Property CurrentUsageMB As Long
        Public Property PeakUsageMB As Long
        Public Property OnSsd As Boolean
    End Class

    Public Class FolderFact
        Public Property Name As String = ""
        Public Property Path As String = ""
        Public Property Bytes As Long
    End Class

    ''' <summary>What DiskSentry found on this PC that affects how much is written to the SSD.</summary>
    Public Class SystemFacts
        Public Property RamBytes As Long
        Public Property PageFiles As New List(Of PageFileFact)
        Public Property HibernationEnabled As Boolean
        Public Property HiberfilBytes As Long
        Public Property FastStartupEnabled As Boolean
        Public Property SystemOnSsd As Boolean
        Public Property SearchServiceRunning As Boolean
        Public Property SearchServiceDisabled As Boolean
        Public Property TempPath As String = ""
        Public Property TempOnSsd As Boolean
        Public Property TempBytes As Long
        Public Property HddFolder As String = ""          ' a folder on a hard disk for TEMP, "" when there is no hard disk
        Public Property BrowserCaches As New List(Of FolderFact)
        Public Property DeliveryCacheBytes As Long
        Public Property RestorePointBytes As Long
        Public Property TopWriters As New List(Of AppTotal)   ' last 7 days
        Public Property DaysRecorded As Integer
    End Class

    ''' <summary>Builds the "Reduce writes" suggestions. Honest about what helps: no myths like turning off the page file.</summary>
    Public Module Advisor

        Public Const GB As Long = 1024L * 1024 * 1024

        Public Function Build(f As SystemFacts) As List(Of Advice)
            Dim list As New List(Of Advice)

            ' ---- the apps that actually write the most ----
            If f.DaysRecorded = 0 OrElse f.TopWriters.Count = 0 Then
                list.Add(New Advice With {.Id = "nohistory", .Impact = Impact.Medium, .Kind = AdviceKind.Info,
                    .Title = "Find out which apps write the most",
                    .Detail = "DiskSentry records writes while it runs. Leave it running (it can sit in the tray and start with Windows - see Settings) for a day, and the biggest writers appear here with tips for each."})
            Else
                Dim days As Integer = Math.Max(1, f.DaysRecorded)
                For Each w In f.TopWriters.Take(6)
                    Dim perDay As Double = w.Written / CDbl(days)
                    If perDay < GB Then Continue For
                    Dim note = AppKnowledge.Find(w.App)
                    Dim name As String = w.App & If(note IsNot Nothing AndAlso note.Friendly <> "", " (" & note.Friendly & ")", "")
                    list.Add(New Advice With {.Id = "app:" & w.App, .Impact = If(perDay >= 10 * GB, Impact.High, Impact.Medium),
                        .Kind = If(w.Path <> "", AdviceKind.Open, AdviceKind.Info), .OpenTarget = w.Path, .ApplyLabel = "Show program file",
                        .SavedBytes = CLng(perDay),
                        .Title = name & " writes about " & Fmt.Bytes(CLng(perDay)) & " a day",
                        .Detail = If(note IsNot Nothing, "What it writes: " & note.Why & vbCrLf & vbCrLf & "What you can do: " & note.Tip,
                                     "DiskSentry has no notes about this program. Look in its settings for a cache, log or download folder: lower the cache size, turn off detailed logging, or move that folder to a hard disk.") &
                                  vbCrLf & vbCrLf & "Recorded over " & days & " day(s): " & Fmt.Bytes(w.Written) & " written."})
                Next
                If Not list.Exists(Function(a) a.Id.StartsWith("app:", StringComparison.Ordinal)) Then
                    Dim top = f.TopWriters(0)
                    list.Add(New Advice With {.Id = "nobigwriter", .Impact = Impact.Low, .Kind = AdviceKind.Info, .IsApplied = True,
                        .Title = "No program writes more than 1 GB a day",
                        .Detail = "Over the " & days & " recorded day(s) the busiest program was " & top.App & " with " & Fmt.Bytes(CLng(top.Written / CDbl(days))) & " a day. That's light: a typical SSD is rated for hundreds of TB, so at this rate wear is no concern. The ""What writes"" page shows the full list."})
                End If
            End If

            ' ---- Fast Startup / hibernation ----
            If f.SystemOnSsd Then
                list.Add(New Advice With {.Id = "faststartup", .Impact = Impact.Medium, .Kind = AdviceKind.Command,
                    .IsApplied = Not f.FastStartupEnabled OrElse Not f.HibernationEnabled, .ApplyLabel = "Turn off Fast Startup",
                    .ApplyCommand = "reg add ""HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power"" /v HiberbootEnabled /t REG_DWORD /d 0 /f",
                    .UndoCommand = If(f.HibernationEnabled, "reg add ""HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power"" /v HiberbootEnabled /t REG_DWORD /d 1 /f", ""),
                    .SavedBytes = f.HiberfilBytes,
                    .Title = "Fast Startup writes part of memory to the SSD at every shutdown",
                    .Detail = "With Fast Startup on, every shutdown saves the Windows kernel's memory to hiberfil.sys (often 1-4 GB). Turning it off makes cold boots a few seconds slower on an SSD, and also avoids some driver and dual-boot problems. Restart (not shut down) works the same either way." &
                               If(f.HibernationEnabled, "", vbCrLf & vbCrLf & "Hibernation is off on this PC, so Fast Startup is off as well.")})
                list.Add(New Advice With {.Id = "hibernate", .Impact = Impact.Low, .Kind = AdviceKind.Command,
                    .IsApplied = Not f.HibernationEnabled, .ApplyLabel = "Turn off hibernation",
                    .ApplyCommand = "powercfg /hibernate off", .UndoCommand = "powercfg /hibernate on",
                    .SavedBytes = f.HiberfilBytes,
                    .Title = "Hibernation" & If(f.HiberfilBytes > 0, " (hiberfil.sys uses " & Fmt.Bytes(f.HiberfilBytes) & ")", ""),
                    .Detail = "Hibernating writes all used memory to the SSD. If you never use Hibernate (and don't need Fast Startup), turning it off frees hiberfil.sys and removes those writes. Laptops that hibernate when the battery runs low lose that safety net - keep it on for a laptop you carry around."})
            End If

            ' ---- page file ----
            Dim ssdPf = f.PageFiles.Where(Function(p) p.OnSsd).ToList()
            If ssdPf.Count > 0 Then
                Dim usedMb As Long = ssdPf.Sum(Function(p) p.CurrentUsageMB)
                Dim peakMb As Long = ssdPf.Sum(Function(p) p.PeakUsageMB)
                Dim ramMb As Long = f.RamBytes \ (1024L * 1024)
                Dim heavy As Boolean = ramMb > 0 AndAlso peakMb > ramMb \ 4
                list.Add(New Advice With {.Id = "pagefile", .Impact = If(heavy, Impact.Medium, Impact.Low), .Kind = AdviceKind.Open,
                    .OpenTarget = "SystemPropertiesPerformance.exe", .ApplyLabel = "Open virtual memory settings", .IsApplied = Not heavy,
                    .Title = If(heavy, "Windows uses the page file a lot (" & Fmt.Bytes(peakMb * 1024L * 1024) & " at peak)", "The page file is barely used - leave it as it is"),
                    .Detail = If(heavy, "The PC runs short of RAM, so Windows moves memory to the page file on the SSD. The real fix is more RAM or fewer heavy programs open at once. Moving the page file to a hard disk cuts SSD writes but makes the PC slower when memory runs short. Don't turn the page file off: programs can crash and Windows can't save crash dumps.",
                                       "The page file on the SSD is using " & usedMb & " MB now (peak " & peakMb & " MB). That's light, so it costs almost no SSD life. Turning it off is a common tip that does more harm than good: programs can crash when memory runs out.")})
            End If

            ' ---- TEMP folder ----
            If f.HddFolder <> "" AndAlso f.SystemOnSsd Then
                list.Add(New Advice With {.Id = "temp", .Impact = Impact.Low, .Kind = AdviceKind.Command, .ApplyLabel = "Move TEMP to the hard disk", .IsApplied = Not f.TempOnSsd,
                    .ApplyCommand = "mkdir """ & f.HddFolder & """ 2>nul & setx TEMP """ & f.HddFolder & """ & setx TMP """ & f.HddFolder & """",
                    .UndoCommand = "setx TEMP ""%USERPROFILE%\AppData\Local\Temp"" & setx TMP ""%USERPROFILE%\AppData\Local\Temp""",
                    .SavedBytes = f.TempBytes,
                    .Title = If(f.TempOnSsd, "Your TEMP folder is on the SSD" & If(f.TempBytes > 0, " (" & Fmt.Bytes(f.TempBytes) & ")", ""), "Your TEMP folder is on a hard disk"),
                    .Detail = "Installers, archive tools and many apps unpack temporary files here. You have a hard disk, so TEMP can live at " & f.HddFolder & " instead. Programs pick it up after they restart (sign out and back in to be sure). Temporary work gets a little slower."})
            End If

            ' ---- search indexer ----
            Dim searchW = f.TopWriters.FirstOrDefault(Function(w) w.App.StartsWith("Search", StringComparison.OrdinalIgnoreCase))
            Dim searchPerDay As Double = If(searchW Is Nothing, 0, searchW.Written / CDbl(Math.Max(1, f.DaysRecorded)))
            If f.SearchServiceRunning OrElse f.SearchServiceDisabled Then
                list.Add(New Advice With {.Id = "indexer-options", .Impact = If(searchPerDay >= 0.5 * GB, Impact.Medium, Impact.Low), .Kind = AdviceKind.Open,
                    .OpenTarget = "control.exe|srchadmin.dll", .ApplyLabel = "Open Indexing Options", .IsApplied = searchPerDay < 0.2 * GB,
                    .Title = "Windows Search indexing" & If(searchPerDay > 0, " writes about " & Fmt.Bytes(CLng(searchPerDay)) & " a day", ""),
                    .Detail = "The search index is rewritten whenever indexed files change. Remove folders with many changing files (Downloads, game libraries, VM disks, code projects) from the indexed locations. Turning the indexer off completely is possible, but searching in Start, Outlook and Explorer gets slow."})
                If searchPerDay >= 2 * GB OrElse f.SearchServiceDisabled Then
                    list.Add(New Advice With {.Id = "indexer-off", .Impact = Impact.Low, .Kind = AdviceKind.Command, .ApplyLabel = "Turn off the indexer",
                        .IsApplied = f.SearchServiceDisabled,
                        .ApplyCommand = "sc config WSearch start= disabled & net stop WSearch /y",
                        .UndoCommand = "sc config WSearch start= delayed-auto & net start WSearch",
                        .Title = "Turn off Windows Search indexing completely",
                        .Detail = "Stops the Windows Search service. Searching still works, but slowly (it reads the folders each time), and Outlook search may stop finding mail. Undo turns it back on; the index is rebuilt then."})
                End If
            End If

            ' ---- browser caches ----
            For Each bc In f.BrowserCaches.Where(Function(b) b.Bytes >= 500L * 1024 * 1024)
                list.Add(New Advice With {.Id = "cache:" & bc.Name, .Impact = Impact.Low, .Kind = AdviceKind.Open, .OpenTarget = bc.Path, .ApplyLabel = "Open the cache folder",
                    .SavedBytes = bc.Bytes,
                    .Title = bc.Name & " cache is " & Fmt.Bytes(bc.Bytes),
                    .Detail = "A browser cache keeps being rewritten as you browse. Clearing it (in the browser: Settings > Privacy > Clear browsing data > Cached images and files) frees the space; it grows back with use. Close the browser before deleting files in this folder by hand."})
            Next

            ' ---- delivery optimization ----
            Dim svcW = f.TopWriters.FirstOrDefault(Function(w) w.App.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase))
            If f.DeliveryCacheBytes >= GB OrElse (svcW IsNot Nothing AndAlso svcW.Written / CDbl(Math.Max(1, f.DaysRecorded)) >= 2 * GB) Then
                list.Add(New Advice With {.Id = "delivery", .Impact = Impact.Low, .Kind = AdviceKind.Open, .OpenTarget = "ms-settings:delivery-optimization", .ApplyLabel = "Open Delivery Optimization",
                    .SavedBytes = f.DeliveryCacheBytes,
                    .Title = "Delivery Optimization keeps update files" & If(f.DeliveryCacheBytes > 0, " (" & Fmt.Bytes(f.DeliveryCacheBytes) & ")", ""),
                    .Detail = "Windows keeps downloaded updates to share them with other PCs. Turn off ""Allow downloads from other devices"" (or limit it to your local network), and lower the cache in Advanced options."})
            End If

            ' ---- restore points ----
            If f.RestorePointBytes > 0 Then
                list.Add(New Advice With {.Id = "restore", .Impact = Impact.Low, .Kind = AdviceKind.Open, .OpenTarget = "SystemPropertiesProtection.exe", .ApplyLabel = "Open System Protection",
                    .IsApplied = True, .SavedBytes = f.RestorePointBytes,
                    .Title = "Restore points use " & Fmt.Bytes(f.RestorePointBytes),
                    .Detail = "Each restore point is a snapshot written when you install updates or programs. Keep System Protection on for the system drive - it can save you after a bad update - but 5-10 % of the disk is plenty (Configure > Max usage)."})
            End If

            ' ---- myths ----
            list.Add(New Advice With {.Id = "myths", .Impact = Impact.Low, .Kind = AdviceKind.Info, .IsApplied = True,
                .Title = "SSD tips that don't help (or hurt)",
                .Detail = "- Turning off the page file: programs crash when memory runs out; the writes are small anyway." & vbCrLf &
                          "- Turning off ""Optimize drives"": for SSDs Windows sends TRIM, it doesn't defragment. TRIM keeps the SSD fast and lowers wear - leave it on." & vbCrLf &
                          "- Turning off SysMain/Superfetch or Prefetch: it mostly reads, not writes." & vbCrLf &
                          "- Registry ""SSD tweaker"" apps: most settings they change are already right on Windows 10/11." & vbCrLf &
                          "Modern SSDs are rated for hundreds of TB written. For most people the real wear comes from a few busy apps, shown at the top of this list."})

            Return list.OrderBy(Function(a) If(a.IsApplied, 1, 0)).ThenByDescending(Function(a) CInt(a.Impact)).ToList()
        End Function
    End Module
End Namespace
