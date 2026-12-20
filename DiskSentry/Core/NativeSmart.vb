Option Strict On

Imports System.Collections.Generic
Imports System.Globalization

Namespace DiskSentry

    ''' <summary>
    ''' Reads the raw health data that DiskSentry gets straight from the drive, without smartctl: the NVMe SMART / Health
    ''' log page (512 bytes) and the ATA SMART data and threshold sectors (512 bytes each). Same method as Nipsis.
    ''' </summary>
    Public Module NativeSmart

        Private ReadOnly _names As New Dictionary(Of Integer, String) From {
            {1, "Raw Read Error Rate"}, {2, "Throughput Performance"}, {3, "Spin Up Time"}, {4, "Start Stop Count"}, {5, "Reallocated Sector Count"},
            {7, "Seek Error Rate"}, {8, "Seek Time Performance"}, {9, "Power On Hours"}, {10, "Spin Retry Count"}, {12, "Power Cycle Count"},
            {170, "Available Reserved Space"}, {171, "Program Fail Count"}, {172, "Erase Fail Count"}, {173, "Wear Leveling Count"},
            {174, "Unexpected Power Loss Count"}, {177, "Wear Leveling Count"}, {179, "Used Reserved Block Count"}, {181, "Program Fail Count"},
            {182, "Erase Fail Count"}, {183, "Runtime Bad Block / SATA Downshift"}, {184, "End-to-End Error"}, {187, "Reported Uncorrectable Errors"},
            {188, "Command Timeout"}, {190, "Airflow Temperature"}, {191, "G-Sense Error Rate"}, {192, "Power-Off Retract Count"},
            {193, "Load Cycle Count"}, {194, "Temperature"}, {195, "Hardware ECC Recovered"}, {196, "Reallocation Event Count"},
            {197, "Current Pending Sector Count"}, {198, "Offline Uncorrectable"}, {199, "UDMA CRC Error Count"}, {200, "Write Error Rate"},
            {202, "Percent Lifetime Remaining"}, {231, "SSD Life Left"}, {232, "Available Reserved Space"}, {233, "Media Wearout Indicator"},
            {235, "POR Recovery Count"}, {241, "Total LBAs Written"}, {242, "Total LBAs Read"}, {246, "Total Host Sector Writes"}, {248, "Percent Life Remaining"}}

        ''' <summary>Attributes whose raw value is a plain count (only the low 32 bits mean something).</summary>
        Private ReadOnly _counts As Integer() = {5, 9, 10, 12, 171, 172, 174, 181, 182, 183, 184, 187, 188, 192, 196, 197, 198, 199}

        ''' <summary>Reads the 30 attribute slots of an ATA SMART data sector, with thresholds from the thresholds sector (may be Nothing).</summary>
        Public Function ParseAta(sector As Byte(), thresholds As Byte()) As List(Of SmartAttribute)
            Dim list As New List(Of SmartAttribute)
            If sector Is Nothing OrElse sector.Length < 362 Then Return list
            Dim thr As New Dictionary(Of Integer, Integer)
            If thresholds IsNot Nothing AndAlso thresholds.Length >= 362 Then
                For i As Integer = 0 To 29
                    Dim o As Integer = 2 + i * 12
                    If thresholds(o) <> 0 Then thr(thresholds(o)) = thresholds(o + 1)
                Next
            End If
            Dim seen As New HashSet(Of Integer)
            For i As Integer = 0 To 29
                Dim o As Integer = 2 + i * 12
                Dim id As Integer = sector(o)
                If id = 0 OrElse Not seen.Add(id) Then Continue For
                Dim raw As Long = 0
                For b As Integer = 5 To 0 Step -1
                    raw = (raw << 8) Or sector(o + 5 + b)
                Next
                Dim shown As Long = raw
                Dim text As String = raw.ToString(CultureInfo.InvariantCulture)
                If id = 190 OrElse id = 194 Then
                    shown = raw And &HFF
                    text = shown.ToString(CultureInfo.InvariantCulture) & " °C"
                ElseIf Array.IndexOf(_counts, id) >= 0 Then
                    shown = raw And &HFFFFFFFFL
                    text = shown.ToString(CultureInfo.InvariantCulture)
                End If
                Dim name As String = Nothing
                If Not _names.TryGetValue(id, name) Then name = "Attribute " & id
                Dim t As Integer = -1
                thr.TryGetValue(id, t)
                If Not thr.ContainsKey(id) Then t = -1
                list.Add(New SmartAttribute With {.Id = id, .Name = name, .Value = sector(o + 3), .Worst = sector(o + 4), .Threshold = t,
                                                  .Raw = shown, .RawText = text, .Meaning = SmartKnowledge.Meaning(id, name.Replace(" ", "_"))})
            Next
            Return list
        End Function

        ''' <summary>Puts parsed ATA attributes into the disk (wear, written, errors, temperature...).</summary>
        Public Sub ApplyAta(d As DiskInfo, attrs As List(Of SmartAttribute))
            If attrs Is Nothing OrElse attrs.Count = 0 Then Return
            d.Attributes.Clear()
            ' units of the "written" counter differ per maker (smartctl knows them from its drive database)
            Dim unit As Long = 512
            Dim model As String = If(d.Model, "").ToUpperInvariant()
            If model.Contains("INTEL") Then unit = 32L * 1024 * 1024
            If model.Contains("KINGSTON") AndAlso (model.Contains("SA400") OrElse model.Contains("SUV")) Then unit = 1024L * 1024 * 1024
            Dim lifeLeft As Integer = -1
            For Each a In attrs
                Select Case a.Id
                    Case 5 : d.ReallocatedSectors = a.Raw
                    Case 197 : d.PendingSectors = a.Raw
                    Case 187, 198 : d.UncorrectableSectors = Math.Max(Math.Max(0, d.UncorrectableSectors), a.Raw)
                    Case 199 : d.CrcErrors = a.Raw
                    Case 9 : d.PowerOnHours = a.Raw
                    Case 12 : d.PowerCycles = a.Raw
                    Case 174 : d.UnsafeShutdowns = a.Raw
                    Case 194, 190
                        If a.Raw > 0 AndAlso a.Raw < 120 AndAlso (a.Id = 194 OrElse d.TemperatureC < 0) Then d.TemperatureC = CInt(a.Raw)
                    Case 241, 246
                        If a.Raw > 0 Then d.WrittenBytes = If(a.Raw > Long.MaxValue \ unit, Long.MaxValue, a.Raw * unit)
                    Case 242
                        If a.Raw > 0 Then d.ReadBytes = If(a.Raw > Long.MaxValue \ unit, Long.MaxValue, a.Raw * unit)
                End Select
                If lifeLeft < 0 AndAlso d.IsSsd AndAlso (a.Id = 231 OrElse a.Id = 233 OrElse a.Id = 177 OrElse a.Id = 202 OrElse a.Id = 169) AndAlso a.Value > 0 AndAlso a.Value <= 100 Then lifeLeft = a.Value
                If a.Threshold > 0 AndAlso a.Value > 0 AndAlso a.Value <= a.Threshold Then
                    a.Level = HealthLevel.Bad
                    a.FailedNow = True
                ElseIf Array.IndexOf(SmartKnowledge.BadIfRawAboveZero, a.Id) >= 0 AndAlso a.Raw > 0 Then
                    a.Level = If(a.Id = 197 OrElse a.Id = 198 OrElse a.Id = 187 OrElse a.Id = 184, HealthLevel.Bad, HealthLevel.Caution)
                ElseIf a.Id = 199 AndAlso a.Raw > 0 Then
                    a.Level = HealthLevel.Caution
                End If
                d.Attributes.Add(a)
            Next
            If lifeLeft >= 0 Then d.PercentUsed = 100 - lifeLeft
            ' an SSD with a wear attribute is an SSD even when Windows didn't say so
            If lifeLeft >= 0 AndAlso Not d.MediaKnown Then d.IsSsd = True : d.MediaKnown = True
            d.SmartAvailable = True
            d.SmartSource = "drive (direct)"
        End Sub

        Private Function U64(b As Byte(), o As Integer) As Long
            Dim v As ULong = BitConverter.ToUInt64(b, o)
            Return If(v > CULng(Long.MaxValue), Long.MaxValue, CLng(v))
        End Function

        ''' <summary>Puts an NVMe SMART / Health Information log page (NVMe log 02h) into the disk.</summary>
        Public Sub ApplyNvmeLog(d As DiskInfo, log As Byte())
            If log Is Nothing OrElse log.Length < 512 Then Return
            d.Attributes.Clear()
            Dim add = Sub(name As String, raw As Long, text As String, lvl As HealthLevel)
                          d.Attributes.Add(New SmartAttribute With {.Name = name, .Raw = raw, .RawText = text, .Meaning = SmartKnowledge.NvmeMeaning(name), .Level = lvl})
                      End Sub
            d.IsNvme = True : d.IsSsd = True : d.MediaKnown = True
            d.CriticalWarning = log(0)
            add("Critical Warning", d.CriticalWarning, "0x" & d.CriticalWarning.ToString("X2", CultureInfo.InvariantCulture), If(d.CriticalWarning <> 0, HealthLevel.Bad, HealthLevel.Good))
            Dim kelvin As Integer = BitConverter.ToUInt16(log, 1)
            If kelvin > 200 AndAlso kelvin < 400 Then
                d.TemperatureC = kelvin - 273
                add("Temperature", d.TemperatureC, d.TemperatureC & " °C", If(d.TemperatureC >= 75, HealthLevel.Caution, HealthLevel.Good))
            End If
            d.AvailableSpare = log(3)
            d.SpareThreshold = log(4)
            add("Available Spare", d.AvailableSpare, d.AvailableSpare & " %", If(d.SpareThreshold > 0 AndAlso d.AvailableSpare <= d.SpareThreshold, HealthLevel.Bad, HealthLevel.Good))
            add("Available Spare Threshold", d.SpareThreshold, d.SpareThreshold & " %", HealthLevel.Good)
            d.PercentUsed = log(5)
            add("Percentage Used", d.PercentUsed, d.PercentUsed & " %", If(d.PercentUsed >= 90, HealthLevel.Bad, If(d.PercentUsed >= 70, HealthLevel.Caution, HealthLevel.Good)))
            Dim r = U64(log, 32), w = U64(log, 48)
            d.ReadBytes = If(r > Long.MaxValue \ 512000, Long.MaxValue, r * 512000L)
            d.WrittenBytes = If(w > Long.MaxValue \ 512000, Long.MaxValue, w * 512000L)
            add("Data Units Written", w, w.ToString("N0", CultureInfo.InvariantCulture) & " (" & Fmt.DecimalTb(d.WrittenBytes) & ")", HealthLevel.Good)
            add("Data Units Read", r, r.ToString("N0", CultureInfo.InvariantCulture) & " (" & Fmt.DecimalTb(d.ReadBytes) & ")", HealthLevel.Good)
            d.PowerCycles = U64(log, 112)
            add("Power Cycles", d.PowerCycles, d.PowerCycles.ToString("N0", CultureInfo.InvariantCulture), HealthLevel.Good)
            d.PowerOnHours = U64(log, 128)
            add("Power On Hours", d.PowerOnHours, d.PowerOnHours.ToString("N0", CultureInfo.InvariantCulture), HealthLevel.Good)
            d.UnsafeShutdowns = U64(log, 144)
            add("Unsafe Shutdowns", d.UnsafeShutdowns, d.UnsafeShutdowns.ToString("N0", CultureInfo.InvariantCulture), HealthLevel.Good)
            d.MediaErrors = U64(log, 160)
            add("Media and Data Integrity Errors", d.MediaErrors, d.MediaErrors.ToString("N0", CultureInfo.InvariantCulture), If(d.MediaErrors > 0, HealthLevel.Bad, HealthLevel.Good))
            Dim el = U64(log, 176)
            add("Error Information Log Entries", el, el.ToString("N0", CultureInfo.InvariantCulture), HealthLevel.Good)
            Dim wt As Long = BitConverter.ToUInt32(log, 192), ct As Long = BitConverter.ToUInt32(log, 196)
            If wt > 0 Then add("Warning Comp. Temperature Time", wt, wt & " min", HealthLevel.Good)
            If ct > 0 Then add("Critical Comp. Temperature Time", ct, ct & " min", HealthLevel.Caution)
            d.SmartAvailable = True
            d.SmartSource = "drive (direct)"
        End Sub
    End Module
End Namespace
