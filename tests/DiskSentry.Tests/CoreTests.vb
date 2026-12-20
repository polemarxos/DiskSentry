Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports Xunit

Namespace DiskSentry.Tests

    Public Class SmartTests
        Private Shared Function Sample(name As String) As String
            Return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", name))
        End Function

        <Fact>
        Public Sub Nvme_IsParsed()
            Dim d As New DiskInfo With {.Number = 0}
            Assert.True(SmartParser.Apply(Sample("nvme.json"), d))
            Assert.True(d.IsNvme)
            Assert.True(d.IsSsd)
            Assert.Equal("Samsung SSD 990 PRO 2TB", d.Model)
            Assert.Equal(3, d.PercentUsed)
            Assert.Equal(97, d.HealthPercent)
            Assert.Equal(58593750L * 512000L, d.WrittenBytes)   ' 30 TB
            Assert.Equal(41, d.TemperatureC)
            Assert.Equal(5321L, d.PowerOnHours)
            Assert.Equal(37L, d.UnsafeShutdowns)
            HealthRules.Evaluate(d)
            Assert.Equal(HealthLevel.Good, d.Level)
            Assert.Empty(d.Problems)
            Assert.Equal("30.0 TB", Fmt.DecimalTb(d.WrittenBytes))
        End Sub

        <Fact>
        Public Sub AtaSsd_LifeAndWrites()
            Dim d As New DiskInfo With {.Number = 1}
            Assert.True(SmartParser.Apply(Sample("ata-ssd.json"), d))
            Assert.True(d.IsSsd)
            Assert.False(d.IsNvme)
            Assert.Equal(12, d.PercentUsed)              ' Crucial 202: normalized 88 = life left
            Assert.Equal(97656250000L * 512, d.WrittenBytes)
            Assert.Equal(38, d.TemperatureC)              ' first number of "38 (Min/Max 0/55)", not the packed raw value
            Assert.Equal(2L, d.ReallocatedSectors)
            HealthRules.Evaluate(d)
            Assert.Equal(HealthLevel.Caution, d.Level)    ' 2 reallocated blocks
            Assert.Contains(d.Problems, Function(p) p.Contains("replaced by spares"))
        End Sub

        <Fact>
        Public Sub FailingHdd_IsBad()
            Dim d As New DiskInfo With {.Number = 2}
            Assert.True(SmartParser.Apply(Sample("ata-hdd-bad.json"), d))
            Assert.False(d.IsSsd)
            Assert.True(d.MediaKnown)
            HealthRules.Evaluate(d)
            Assert.Equal(HealthLevel.Bad, d.Level)
            Assert.Contains(d.Problems, Function(p) p.Contains("FAILED"))
            Assert.Contains(d.Problems, Function(p) p.Contains("unstable sector"))
            Assert.Equal(4L, d.UncorrectableSectors)
            Assert.Equal("Hard disk", d.KindText)
        End Sub

        <Fact>
        Public Sub BadJson_ReturnsFalse()
            Dim d As New DiskInfo()
            Assert.False(SmartParser.Apply("not json", d))
            Assert.False(SmartParser.Apply("{""smartctl"":{""messages"":[{""string"":""Unable to detect device type""}]}}", d))
            Assert.Contains("Unable to detect", d.SmartError)
        End Sub

        <Fact>
        Public Sub WrittenUnits()
            Assert.Equal(10L * 32 * 1024 * 1024, SmartParser.WrittenFrom(241, "Host_Writes_32MiB", 10, 512))
            Assert.Equal(5L * 1024 * 1024 * 1024, SmartParser.WrittenFrom(241, "Lifetime_Writes_GiB", 5, 512))
            Assert.Equal(1000L * 512, SmartParser.WrittenFrom(241, "Total_LBAs_Written", 1000, 512))
            Assert.Equal(-1L, SmartParser.WrittenFrom(9, "Power_On_Hours", 1000, 512))
        End Sub

        <Fact>
        Public Sub HotNvme_IsCaution()
            Dim d As New DiskInfo With {.IsNvme = True, .IsSsd = True, .MediaKnown = True, .TemperatureC = 72, .PercentUsed = 5, .SmartAvailable = True}
            HealthRules.Evaluate(d)
            Assert.Equal(HealthLevel.Caution, d.Level)
        End Sub

        <Fact>
        Public Sub NoData_IsUnknown()
            Dim d As New DiskInfo()
            HealthRules.Evaluate(d)
            Assert.Equal(HealthLevel.Unknown, d.Level)
        End Sub
    End Class

    Public Class WearTests
        Private Shared Function Ssd() As DiskInfo
            Return New DiskInfo With {.Model = "X", .Serial = "1", .IsSsd = True, .MediaKnown = True, .PercentUsed = 10, .WrittenBytes = 60L * 1000000000000L}
        End Function

        <Fact>
        Public Sub Forecast_FromCounterHistory()
            Dim d = Ssd()
            Dim samples As New List(Of WearSample) From {
                New WearSample With {.DiskKey = d.Key, .Day = "2026-12-01", .HealthPercent = 90, .WrittenBytes = 59L * 1000000000000L},
                New WearSample With {.DiskKey = d.Key, .Day = "2026-12-21", .HealthPercent = 90, .WrittenBytes = 60L * 1000000000000L}}
            Dim f = WearPredictor.Forecast(d, samples, 0, -1, New DateTime(2026, 12, 21))
            Assert.Equal(50000000000.0, f.WritesPerDay, 0)          ' 1 TB in 20 days = 50 GB/day
            Assert.Equal(6000000000000.0, f.BytesPerPercent, 0)     ' 60 TB / 10 %
            Assert.Equal(90 * 6000000000000.0 / 50000000000.0, f.DaysLeft, 3)   ' 10800 days
            Assert.Equal("30 years", Fmt.Days(f.DaysLeft))
        End Sub

        <Fact>
        Public Sub Forecast_FallsBackToLedgerAndTbw()
            Dim d As New DiskInfo With {.IsSsd = True, .MediaKnown = True, .WrittenBytes = 100L * 1000000000000L}
            Dim f = WearPredictor.Forecast(d, New List(Of WearSample), 600L * 1000000000000L, 100000000000.0, DateTime.Today)
            Assert.Equal(6000000000000.0, f.BytesPerPercent, 0)
            ' 100 of 600 TB used -> 83 % left; 83 * 6 TB / 100 GB per day
            Assert.Equal(83 * 6000000000000.0 / 100000000000.0, f.DaysLeft, 3)
            Assert.Contains("rated endurance", f.Summary)
        End Sub

        <Fact>
        Public Sub Forecast_NoHistory()
            Dim f = WearPredictor.Forecast(Ssd(), New List(Of WearSample), 0, -1, DateTime.Today)
            Assert.Contains("Not enough history", f.Summary)
            Dim hdd As New DiskInfo With {.IsSsd = False, .MediaKnown = True}
            Assert.Contains("Hard disks", WearPredictor.Forecast(hdd, New List(Of WearSample), 0, -1, DateTime.Today).Summary)
        End Sub

        <Fact>
        Public Sub WearHistory_OnePerDay_AndSaves()
            Dim h As New WearHistory()
            Dim d = Ssd()
            h.Record(d, New DateTime(2026, 12, 20))
            d.PercentUsed = 11
            h.Record(d, New DateTime(2026, 12, 20))
            h.Record(d, New DateTime(2026, 12, 21))
            Assert.Equal(2, h.ForDisk(d.Key).Count)
            Assert.Equal(89, h.ForDisk(d.Key)(0).HealthPercent)
            Assert.Equal("2026-12-20", h.PreviousOf(d.Key, New DateTime(2026, 12, 21)).Day)
            Dim f = Path.Combine(Path.GetTempPath(), "ds-wear-" & Guid.NewGuid().ToString("N") & ".json")
            h.Save(f)
            Assert.Equal(2, WearHistory.Load(f).Samples.Count)
            File.Delete(f)
        End Sub
    End Class

    Public Class HistoryTests
        <Fact>
        Public Sub Ledger_And_Store_Sum()
            Dim dir = Path.Combine(Path.GetTempPath(), "ds-hist-" & Guid.NewGuid().ToString("N"))
            Dim store As New WriteHistoryStore(dir)
            Dim led As New WriteLedger()
            led.Add("chrome.exe", "C:\c.exe", 0, True, 1000)
            led.Add("chrome.exe", "", 0, True, 500)
            led.Add("chrome.exe", "", 1, True, 200)
            led.Add("steam.exe", "", 1, False, 999)
            Dim day1 = New DateTime(2026, 12, 19)
            store.Merge(day1, led.Take())
            Assert.Empty(led.Take())
            led.Add("chrome.exe", "", 0, True, 100)
            store.Merge(day1, led.Take())
            led.Add("steam.exe", "", 1, True, 5000)
            store.Merge(day1.AddDays(1), led.Take())

            Dim days = store.Days(day1, day1.AddDays(1))
            Dim all = WriteHistoryStore.Totals(days)
            Assert.Equal("steam.exe", all(0).App)
            Assert.Equal(5000L, all(0).Written)
            Assert.Equal(999L, all(0).Read)
            Dim chrome = all.First(Function(x) x.App = "chrome.exe")
            Assert.Equal(1800L, chrome.Written)
            Assert.Equal(1600L, chrome.WrittenPerDisk(0))
            Assert.Equal("C:\c.exe", chrome.Path)
            Assert.Equal(1, chrome.Days)
            Assert.Equal(1600L, WriteHistoryStore.Totals(days, 0).Single().Written)
            Assert.Equal(1600L, WriteHistoryStore.DailyWritten(days, 0)(0).Value)
            Assert.Equal((1600.0 + 0) / 2, WriteHistoryStore.AveragePerDay(days, 0))

            store.Prune(7, day1.AddDays(30))
            Assert.Empty(Directory.GetFiles(dir))
            Directory.Delete(dir, True)
        End Sub

        <Fact>
        Public Sub Alerts_IgnoredAppsAndDisks()
            Dim a As New AlertTracker()
            Dim t0 = New DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc).Ticks
            a.Add("chrome.exe", 800, t0, 2)       ' C:
            a.Add("steam.exe", 900, t0, 1)        ' D: (ignored disk)
            a.Add("steam.exe", 300, t0, 2)
            a.Add("System", 5000, t0, 2)
            Dim f As New AlertFilter()
            f.IgnoredApps.Add("Chrome.exe")
            f.IgnoredDisks.Add(1)
            Assert.False(f.Allows("System", 2))
            Assert.False(f.Allows("chrome.exe", 2))
            Assert.False(f.Allows("steam.exe", 1))
            Assert.True(f.Allows("steam.exe", 2))
            Assert.Equal(300L, a.LastHour("steam.exe", t0, f))
            Assert.Equal(1200L, a.LastHour("steam.exe", t0))
            ' only steam's 300 on C: counts: under the limit, so no alert
            Assert.Empty(a.TakeOverLimit(500, t0, 6, f))
            ' without the filter, steam (1200) and chrome (800) are over 500
            Dim all = a.TakeOverLimit(500, t0, 6)
            Assert.Contains(all, Function(k) k.Key = "steam.exe")
        End Sub

        <Fact>
        Public Sub Alerts_OncePerCooldown()
            Dim a As New AlertTracker()
            Dim t0 = New DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc).Ticks
            a.Add("x.exe", 600, t0)
            a.Add("x.exe", 600, t0 + TimeSpan.TicksPerMinute * 30)
            a.Add("y.exe", 10, t0)
            Assert.Equal(1200L, a.LastHour("x.exe", t0 + TimeSpan.TicksPerMinute * 30))
            Dim hit = a.TakeOverLimit(1000, t0 + TimeSpan.TicksPerMinute * 30, 6)
            Assert.Single(hit)
            Assert.Equal("x.exe", hit(0).Key)
            Assert.Empty(a.TakeOverLimit(1000, t0 + TimeSpan.TicksPerMinute * 31, 6))
            ' an hour later the first 600 have dropped out
            Assert.Equal(600L, a.LastHour("x.exe", t0 + TimeSpan.TicksPerMinute * 75))
        End Sub
    End Class

    Public Class AdviceAndChecksTests
        <Fact>
        Public Sub Advisor_TopWriterAndHonestPageFile()
            Dim f As New SystemFacts With {.SystemOnSsd = True, .HibernationEnabled = True, .FastStartupEnabled = True, .HiberfilBytes = 3L * Advisor.GB,
                .RamBytes = 32L * Advisor.GB, .DaysRecorded = 2, .HddFolder = "D:\Temp", .TempOnSsd = True}
            f.PageFiles.Add(New PageFileFact With {.Path = "C:\pagefile.sys", .OnSsd = True, .CurrentUsageMB = 200, .PeakUsageMB = 400})
            f.TopWriters.Add(New AppTotal With {.App = "qbittorrent.exe", .Path = "C:\q.exe", .Written = 60L * Advisor.GB})
            f.TopWriters.Add(New AppTotal With {.App = "notepad.exe", .Written = 10L * 1024 * 1024})
            Dim list = Advisor.Build(f)
            Assert.Equal("app:qbittorrent.exe", list(0).Id)                 ' 30 GB/day: high impact, first
            Assert.Equal(Impact.High, list(0).Impact)
            Assert.Contains("pre-allocate", list(0).Detail)
            Assert.DoesNotContain(list, Function(a) a.Id = "app:notepad.exe")
            Dim pf = list.Single(Function(a) a.Id = "pagefile")
            Assert.True(pf.IsApplied)
            Assert.Contains("leave it", pf.Title)
            Assert.False(list.Single(Function(a) a.Id = "faststartup").IsApplied)
            Assert.Contains("setx TEMP", list.Single(Function(a) a.Id = "temp").ApplyCommand)
            Assert.Equal("myths", list.Last().Id)
        End Sub

        <Fact>
        Public Sub Advisor_IgnoresSystemAndCaches()
            Dim f As New SystemFacts With {.DaysRecorded = 1}
            f.TopWriters.Add(New AppTotal With {.App = "System", .Written = 50L * Advisor.GB})
            f.TopWriters.Add(New AppTotal With {.App = "steam.exe", .Written = 2L * Advisor.GB})
            f.BrowserCaches.Add(New FolderFact With {.Name = "Chrome", .Path = "x", .Bytes = 2L * Advisor.GB})
            Dim list = Advisor.Build(f)
            Assert.DoesNotContain(list, Function(a) a.Id = "app:System")
            Assert.DoesNotContain(list, Function(a) a.Id.StartsWith("cache:"))
            Assert.Equal("app:steam.exe", list(0).Id)
        End Sub

        <Fact>
        Public Sub Advisor_LightWriters()
            Dim f As New SystemFacts With {.DaysRecorded = 3}
            f.TopWriters.Add(New AppTotal With {.App = "chrome.exe", .Written = 300L * 1024 * 1024})
            Dim list = Advisor.Build(f)
            Dim a = list.Single(Function(x) x.Id = "nobigwriter")
            Assert.Contains("100 MB a day", a.Detail)
        End Sub

        <Fact>
        Public Sub Forecast_ZeroWear()
            Dim d As New DiskInfo With {.IsSsd = True, .MediaKnown = True, .PercentUsed = 0, .WrittenBytes = 1000}
            Dim f = WearPredictor.Forecast(d, New List(Of WearSample), 0, 5000000.0, DateTime.Today)
            Assert.Contains("still at 0 %", f.Summary)
        End Sub

        <Fact>
        Public Sub Advisor_NoHistory()
            Dim list = Advisor.Build(New SystemFacts())
            Assert.Contains(list, Function(a) a.Id = "nohistory")
            Assert.DoesNotContain(list, Function(a) a.Id = "faststartup")
        End Sub

        <Fact>
        Public Sub Chkdsk_Results()
            Assert.Equal(HealthLevel.Good, CheckParser.Chkdsk("Windows has scanned the file system and found no problems." & vbCrLf & "No further action is required.", 0).Level)
            Assert.Equal(HealthLevel.Bad, CheckParser.Chkdsk("   1,024 KB in bad sectors.", 0).Level)
            Assert.Equal(HealthLevel.Caution, CheckParser.Chkdsk("Windows has scanned the file system and found problems.", 0).Level)
            Assert.Equal(HealthLevel.Caution, CheckParser.Chkdsk("Chkdsk cannot run because the volume is in use by another process.", 3).Level)
            Assert.Equal(HealthLevel.Caution, CheckParser.Chkdsk("(other language)", 3).Level)
            Assert.Equal(HealthLevel.Good, CheckParser.Chkdsk("(other language)", 0).Level)
        End Sub

        <Fact>
        Public Sub SurfaceScan_Levels()
            Dim r As New SurfaceScanResult With {.TotalBytes = 100, .BytesRead = 100, .AverageMBps = 500}
            r.Count(10) : r.Count(400) : r.Count(2000)
            Assert.Equal(1, r.SlowBlocks)
            Assert.Equal(1, r.VerySlowBlocks)
            Assert.Equal(HealthLevel.Good, r.Level)
            r.BadBlocks.Add(4096)
            Assert.Equal(HealthLevel.Bad, r.Level)
            Assert.Contains("bad sectors", r.Summary())
        End Sub

        <Fact>
        Public Sub Report_Builds()
            Dim d As New DiskInfo With {.Number = 0, .Model = "Disk <A>", .IsSsd = True, .MediaKnown = True, .PercentUsed = 4}
            HealthRules.Evaluate(d)
            Dim html = HtmlReport.Build("1.0.0", "PC", New List(Of DiskInfo) From {d}, New Dictionary(Of String, WearForecast),
                                        New List(Of AppTotal) From {New AppTotal With {.App = "chrome.exe", .Written = 5000}}, 1, Advisor.Build(New SystemFacts()))
            Assert.Contains("Disk &lt;A&gt;", html)
            Assert.Contains("chrome.exe", html)
            Assert.Contains("96 %", html)
        End Sub

        <Fact>
        Public Sub Formatting()
            Assert.Equal("1.00 GB", Fmt.Bytes(1024L * 1024 * 1024))
            Assert.Equal("-", Fmt.Bytes(-1))
            Assert.Equal("more than 50 years", Fmt.Days(365 * 60))
            Assert.Equal("6 months", Fmt.Days(183))
            Assert.Equal("12 days", Fmt.Days(12.4))
            Assert.Contains("1.0 years", Fmt.Hours(8766))
            Assert.Equal("Model|SER", New DiskInfo With {.Model = "Model", .Serial = "ser"}.Key.Replace("MODEL", "Model"))
        End Sub
    End Class
End Namespace
