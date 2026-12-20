Imports System.Collections.Generic
Imports Xunit

Namespace DiskSentry.Tests

    Public Class NativeSmartTests

        Private Shared Sub PutAttr(sector As Byte(), slot As Integer, id As Integer, value As Integer, worst As Integer, raw As Long)
            Dim o As Integer = 2 + slot * 12
            sector(o) = CByte(id)
            sector(o + 3) = CByte(value)
            sector(o + 4) = CByte(worst)
            For b As Integer = 0 To 5
                sector(o + 5 + b) = CByte((raw >> (8 * b)) And &HFF)
            Next
        End Sub

        <Fact>
        Public Sub SamsungSata_FromSector()
            ' like a Samsung 870 EVO: 177 = wear leveling (normalized = life left), 241 = LBAs written, 190 = airflow temperature
            Dim s(511) As Byte
            PutAttr(s, 0, 5, 100, 100, 0)
            PutAttr(s, 1, 9, 98, 98, 10066)
            PutAttr(s, 2, 12, 99, 99, 512)
            PutAttr(s, 3, 177, 97, 97, 31)
            PutAttr(s, 4, 187, 100, 100, 3)
            PutAttr(s, 5, 190, 69, 52, &H340031L)          ' 49 °C in the low byte, min/max packed above
            PutAttr(s, 6, 241, 99, 99, 39062500000L)      ' 20 TB in 512-byte LBAs
            Dim t(511) As Byte
            t(2) = 5 : t(3) = 10
            Dim attrs = NativeSmart.ParseAta(s, t)
            Assert.Equal(7, attrs.Count)
            Assert.Equal(10, attrs(0).Threshold)
            Assert.Equal(-1, attrs(1).Threshold)
            Dim d As New DiskInfo With {.Model = "Samsung SSD 870 EVO 1TB", .IsSsd = True, .MediaKnown = True, .Bus = "SATA"}
            NativeSmart.ApplyAta(d, attrs)
            Assert.Equal(97, d.HealthPercent)
            Assert.Equal(39062500000L * 512, d.WrittenBytes)
            Assert.Equal(49, d.TemperatureC)
            Assert.Equal(10066L, d.PowerOnHours)
            Assert.Equal(3L, d.UncorrectableSectors)
            Assert.Equal(3L, d.ErrorCount)
            Assert.Equal("drive (direct)", d.SmartSource)
            Assert.Equal("Wear Leveling Count", attrs(3).Name)
            HealthRules.Evaluate(d)
            Assert.Equal(HealthLevel.Bad, d.Level)           ' 187 > 0: data the drive could not correct
        End Sub

        <Fact>
        Public Sub BelowThreshold_IsFailing()
            Dim s(511) As Byte
            PutAttr(s, 0, 5, 9, 9, 2000)
            Dim t(511) As Byte
            t(2) = 5 : t(3) = 10
            Dim d As New DiskInfo With {.Model = "HDD", .MediaKnown = True}
            NativeSmart.ApplyAta(d, NativeSmart.ParseAta(s, t))
            Assert.True(d.Attributes(0).FailedNow)
            HealthRules.Evaluate(d)
            Assert.Equal(HealthLevel.Bad, d.Level)
            Assert.Equal(-1, d.HealthPercent)               ' hard disk: no wear %
        End Sub

        <Fact>
        Public Sub NvmeLog()
            Dim log(511) As Byte
            BitConverter.GetBytes(CUShort(273 + 38)).CopyTo(log, 1)
            log(3) = 100 : log(4) = 10 : log(5) = 4
            BitConverter.GetBytes(20000000UL).CopyTo(log, 48)    ' 10.24 TB written
            BitConverter.GetBytes(30000000UL).CopyTo(log, 32)
            BitConverter.GetBytes(812UL).CopyTo(log, 112)
            BitConverter.GetBytes(5321UL).CopyTo(log, 128)
            BitConverter.GetBytes(37UL).CopyTo(log, 144)
            Dim d As New DiskInfo With {.Bus = "NVMe"}
            NativeSmart.ApplyNvmeLog(d, log)
            Assert.Equal(96, d.HealthPercent)
            Assert.Equal(38, d.TemperatureC)
            Assert.Equal(20000000L * 512000, d.WrittenBytes)
            Assert.Equal(5321L, d.PowerOnHours)
            Assert.Equal(37L, d.UnsafeShutdowns)
            Assert.Equal(0L, d.ErrorCount)
            Assert.True(d.IsNvme)
            HealthRules.Evaluate(d)
            Assert.Equal(HealthLevel.Good, d.Level)
        End Sub

        <Fact>
        Public Sub EmptyOrShort_IsIgnored()
            Assert.Empty(NativeSmart.ParseAta(Nothing, Nothing))
            Assert.Empty(NativeSmart.ParseAta(New Byte(100) {}, Nothing))
            Dim d As New DiskInfo()
            NativeSmart.ApplyNvmeLog(d, New Byte(10) {})
            Assert.False(d.SmartAvailable)
            Assert.Equal(-1L, d.ErrorCount)
        End Sub
    End Class
End Namespace
