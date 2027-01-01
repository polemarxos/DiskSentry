Imports Xunit

Namespace DiskSentry.Tests

    Public Class CacheAttributionTests

        <Theory>
        <InlineData("C:\$LogFile", True)>
        <InlineData("C:\$Mft", True)>
        <InlineData("C:\$Extend\$UsnJrnl:$J", True)>
        <InlineData("\Device\HarddiskVolume3\$Bitmap", True)>
        <InlineData("C:\pagefile.sys", True)>
        <InlineData("D:\swapfile.sys", True)>
        <InlineData("C:\System Volume Information\tracking.log", True)>
        <InlineData("", True)>
        <InlineData("C:\Users\me\AppData\Local\Google\Chrome\User Data\Default\Cache\data_1", False)>
        <InlineData("C:\Games\save$1.dat", False)>
        Public Sub SystemFiles(file As String, expected As Boolean)
            Assert.Equal(expected, CacheAttribution.IsSystemFile(file))
        End Sub

        <Fact>
        Public Sub Credits_OnlyRecentWrites_OfRunningPrograms()
            Dim c As New CacheAttribution()
            Dim t0 = New DateTime(2027, 1, 1, 10, 0, 0, DateTimeKind.Utc).Ticks
            Dim f = "C:\Users\me\file.bin"
            c.Record(f, 1234, t0)
            Assert.Equal(1234, c.Owner(f, t0 + TimeSpan.TicksPerSecond * 5))
            ' long after the program wrote, the write is Windows' own
            Assert.Equal(-1, c.Owner(f, t0 + TimeSpan.TicksPerSecond * (CacheAttribution.WindowSeconds + 1)))
            ' after the program exits, nothing is credited to it
            c.Record(f, 1234, t0)
            c.ProcessExited(1234)
            Assert.Equal(-1, c.Owner(f, t0 + TimeSpan.TicksPerSecond))
            ' a new process that gets the same id is credited again
            c.ProcessStarted(1234)
            c.Record(f, 1234, t0)
            Assert.Equal(1234, c.Owner(f, t0 + TimeSpan.TicksPerSecond))
        End Sub

        <Fact>
        Public Sub NeverCredits_SystemFiles()
            Dim c As New CacheAttribution()
            Dim t0 = DateTime.UtcNow.Ticks
            ' a folder scan makes NTFS write its journal on the scanning program's thread
            c.Record("C:\$LogFile", 555, t0)
            c.Record("C:\$Mft", 555, t0)
            Assert.Equal(-1, c.Owner("C:\$LogFile", t0 + TimeSpan.TicksPerSecond))
            Assert.Equal(-1, c.Owner("C:\$Mft", t0))
            c.Record("C:\x.txt", 4, t0)
            Assert.Equal(-1, c.Owner("C:\x.txt", t0))
        End Sub
    End Class
End Namespace
