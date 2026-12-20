Option Strict On

Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Text.Json

Namespace DiskSentry

    ''' <summary>Reads the JSON output of "smartctl -j -a" into a DiskInfo (ATA/SATA and NVMe disks).</summary>
    Public Module SmartParser

        ''' <summary>Fills disk from smartctl JSON. Returns False when the output holds no SMART data (e.g. the device could not be opened).</summary>
        Public Function Apply(json As String, disk As DiskInfo) As Boolean
            If String.IsNullOrWhiteSpace(json) Then Return False
            Dim doc As JsonDocument
            Try
                doc = JsonDocument.Parse(json)
            Catch ex As JsonException
                disk.SmartError = "smartctl output could not be read."
                Return False
            End Try
            Using doc
                Dim root = doc.RootElement
                Dim msgs = Messages(root)

                Dim model = Str(root, "model_name")
                If model = "" Then model = Str(root, "model_family")
                If model <> "" AndAlso disk.Model = "" Then disk.Model = model
                If Str(root, "serial_number") <> "" Then disk.Serial = Str(root, "serial_number")
                If Str(root, "firmware_version") <> "" Then disk.Firmware = Str(root, "firmware_version")
                Dim cap = Lng(Prop(root, "user_capacity"), "bytes")
                If cap > 0 AndAlso disk.SizeBytes <= 0 Then disk.SizeBytes = cap

                Dim protocol As String = Str(Prop(root, "device"), "protocol")
                If protocol.Equals("NVMe", StringComparison.OrdinalIgnoreCase) Then
                    disk.IsNvme = True : disk.IsSsd = True : disk.MediaKnown = True
                    If disk.Bus = "" Then disk.Bus = "NVMe"
                Else
                    Dim rr As JsonElement
                    If root.TryGetProperty("rotation_rate", rr) AndAlso rr.ValueKind = JsonValueKind.Number Then
                        disk.IsSsd = (rr.GetInt64() = 0)
                        disk.MediaKnown = True
                    End If
                End If

                Dim ss As JsonElement
                If root.TryGetProperty("smart_status", ss) AndAlso ss.ValueKind = JsonValueKind.Object Then
                    Dim p As JsonElement
                    If ss.TryGetProperty("passed", p) AndAlso (p.ValueKind = JsonValueKind.True OrElse p.ValueKind = JsonValueKind.False) Then disk.SmartPassed = p.GetBoolean()
                End If

                Dim t = Lng(Prop(root, "temperature"), "current", -1)
                If t > 0 Then disk.TemperatureC = CInt(t)
                Dim poh = Lng(Prop(root, "power_on_time"), "hours", -1)
                If poh >= 0 Then disk.PowerOnHours = poh
                Dim pc = Lng(root, "power_cycle_count", -1)
                If pc >= 0 Then disk.PowerCycles = pc

                Dim gotData As Boolean = disk.SmartPassed.HasValue
                Dim nv As JsonElement
                If root.TryGetProperty("nvme_smart_health_information_log", nv) AndAlso nv.ValueKind = JsonValueKind.Object Then
                    ReadNvme(nv, disk)
                    gotData = True
                End If
                Dim ata As JsonElement
                If root.TryGetProperty("ata_smart_attributes", ata) AndAlso ata.ValueKind = JsonValueKind.Object Then
                    ReadAta(ata, disk, LogicalBlockSize(root))
                    gotData = True
                End If
                ReadDeviceStatistics(root, disk)
                ReadSelfTests(root, disk)

                disk.SmartAvailable = gotData
                If gotData Then disk.SmartSource = "smartctl"
                If Not gotData Then disk.SmartError = If(msgs <> "", msgs, "The disk did not report SMART data.")
                Return gotData
            End Using
        End Function

        Private Sub ReadNvme(nv As JsonElement, d As DiskInfo)
            Dim add = Sub(name As String, raw As Long, text As String, lvl As HealthLevel)
                          d.Attributes.Add(New SmartAttribute With {.Name = name, .Raw = raw, .RawText = text, .Meaning = SmartKnowledge.NvmeMeaning(name), .Level = lvl})
                      End Sub
            d.CriticalWarning = CInt(Lng(nv, "critical_warning", 0))
            add("Critical Warning", d.CriticalWarning, "0x" & d.CriticalWarning.ToString("X2", CultureInfo.InvariantCulture), If(d.CriticalWarning <> 0, HealthLevel.Bad, HealthLevel.Good))
            Dim t = Lng(nv, "temperature", -1)
            If t > 0 Then
                d.TemperatureC = CInt(t)
                add("Temperature", t, t & " °C", If(t >= 75, HealthLevel.Caution, HealthLevel.Good))
            End If
            d.AvailableSpare = CInt(Lng(nv, "available_spare", -1))
            d.SpareThreshold = CInt(Lng(nv, "available_spare_threshold", -1))
            If d.AvailableSpare >= 0 Then add("Available Spare", d.AvailableSpare, d.AvailableSpare & " %", If(d.SpareThreshold > 0 AndAlso d.AvailableSpare <= d.SpareThreshold, HealthLevel.Bad, HealthLevel.Good))
            If d.SpareThreshold >= 0 Then add("Available Spare Threshold", d.SpareThreshold, d.SpareThreshold & " %", HealthLevel.Good)
            Dim pu = Lng(nv, "percentage_used", -1)
            If pu >= 0 Then
                d.PercentUsed = CInt(Math.Min(255, pu))
                add("Percentage Used", pu, pu & " %", If(pu >= 90, HealthLevel.Bad, If(pu >= 70, HealthLevel.Caution, HealthLevel.Good)))
            End If
            ' NVMe data units are 1000 blocks of 512 bytes
            Dim w = Lng(nv, "data_units_written", -1)
            If w >= 0 Then
                d.WrittenBytes = w * 512000L
                add("Data Units Written", w, w.ToString("N0", CultureInfo.InvariantCulture) & " (" & Fmt.DecimalTb(d.WrittenBytes) & ")", HealthLevel.Good)
            End If
            Dim r = Lng(nv, "data_units_read", -1)
            If r >= 0 Then
                d.ReadBytes = r * 512000L
                add("Data Units Read", r, r.ToString("N0", CultureInfo.InvariantCulture) & " (" & Fmt.DecimalTb(d.ReadBytes) & ")", HealthLevel.Good)
            End If
            Dim pc = Lng(nv, "power_cycles", -1)
            If pc >= 0 Then d.PowerCycles = pc : add("Power Cycles", pc, pc.ToString("N0", CultureInfo.InvariantCulture), HealthLevel.Good)
            Dim poh = Lng(nv, "power_on_hours", -1)
            If poh >= 0 Then d.PowerOnHours = poh : add("Power On Hours", poh, poh.ToString("N0", CultureInfo.InvariantCulture), HealthLevel.Good)
            Dim us = Lng(nv, "unsafe_shutdowns", -1)
            If us >= 0 Then d.UnsafeShutdowns = us : add("Unsafe Shutdowns", us, us.ToString("N0", CultureInfo.InvariantCulture), HealthLevel.Good)
            Dim mErr = Lng(nv, "media_errors", -1)
            If mErr >= 0 Then d.MediaErrors = mErr : add("Media and Data Integrity Errors", mErr, mErr.ToString("N0", CultureInfo.InvariantCulture), If(mErr > 0, HealthLevel.Bad, HealthLevel.Good))
            Dim el = Lng(nv, "num_err_log_entries", -1)
            If el >= 0 Then add("Error Information Log Entries", el, el.ToString("N0", CultureInfo.InvariantCulture), HealthLevel.Good)
            Dim wt = Lng(nv, "warning_temp_time", -1)
            If wt > 0 Then add("Warning Comp. Temperature Time", wt, wt & " min", HealthLevel.Good)
            Dim ct = Lng(nv, "critical_comp_time", -1)
            If ct > 0 Then add("Critical Comp. Temperature Time", ct, ct & " min", HealthLevel.Caution)
        End Sub

        Private Function LogicalBlockSize(root As JsonElement) As Long
            Dim n = Lng(root, "logical_block_size", 512)
            Return If(n >= 512, n, 512)
        End Function

        ' normalized values of these attributes are "life left %" on the SSDs that have them (first found wins)
        Private ReadOnly LifeLeftIds As Integer() = {231, 233, 177, 202, 169, 248}

        Private Sub ReadAta(ata As JsonElement, d As DiskInfo, blockSize As Long)
            Dim table As JsonElement
            If Not ata.TryGetProperty("table", table) OrElse table.ValueKind <> JsonValueKind.Array Then Return
            Dim lifeLeft As New Dictionary(Of Integer, Integer)
            For Each a In table.EnumerateArray()
                Dim id = CInt(Lng(a, "id", 0))
                Dim name = Str(a, "name")
                Dim raw As Long = 0
                Dim rawText As String = ""
                Dim rawEl As JsonElement
                If a.TryGetProperty("raw", rawEl) Then
                    raw = Lng(rawEl, "value", 0)
                    rawText = Str(rawEl, "string")
                End If
                ' many disks pack extra numbers into the high bytes (min/max temperature, etc.): the string's first number is the real value
                Dim first As Long = FirstNumber(rawText, raw)
                Dim attr As New SmartAttribute With {.Id = id, .Name = name.Replace("_", " "), .Value = CInt(Lng(a, "value", -1)),
                    .Worst = CInt(Lng(a, "worst", -1)), .Threshold = CInt(Lng(a, "thresh", -1)), .Raw = first,
                    .RawText = If(rawText <> "", rawText, raw.ToString(CultureInfo.InvariantCulture)),
                    .Meaning = SmartKnowledge.Meaning(id, name)}
                Dim wf = Str(a, "when_failed")
                attr.FailedNow = wf.Equals("now", StringComparison.OrdinalIgnoreCase)

                Select Case id
                    Case 5 : d.ReallocatedSectors = first
                    Case 197 : d.PendingSectors = first
                    Case 198 : d.UncorrectableSectors = Math.Max(Math.Max(0, d.UncorrectableSectors), first)
                    Case 187 : d.UncorrectableSectors = Math.Max(Math.Max(0, d.UncorrectableSectors), first)
                    Case 199 : d.CrcErrors = first
                    Case 9 : If d.PowerOnHours < 0 Then d.PowerOnHours = first
                    Case 12 : If d.PowerCycles < 0 Then d.PowerCycles = first
                    Case 174, 192
                        If d.UnsafeShutdowns < 0 AndAlso (name.IndexOf("Unexpect", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                                                          name.IndexOf("Unsafe", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                                                          name.IndexOf("Power-Off_Retract", StringComparison.OrdinalIgnoreCase) >= 0) Then d.UnsafeShutdowns = first
                    Case 194, 190 : If d.TemperatureC < 0 AndAlso first > 0 AndAlso first < 120 Then d.TemperatureC = CInt(first)
                End Select
                Dim wb = WrittenFrom(id, name, first, blockSize)
                If wb > 0 AndAlso d.WrittenBytes < 0 Then d.WrittenBytes = wb
                Dim rb = ReadFrom(id, name, first, blockSize)
                If rb > 0 AndAlso d.ReadBytes < 0 Then d.ReadBytes = rb
                If Array.IndexOf(LifeLeftIds, id) >= 0 AndAlso attr.Value >= 0 AndAlso attr.Value <= 100 AndAlso IsLifeName(name) Then lifeLeft(id) = attr.Value

                attr.Level = AttrLevel(attr)
                d.Attributes.Add(attr)
            Next
            If d.PercentUsed < 0 Then
                For Each id In LifeLeftIds
                    If lifeLeft.ContainsKey(id) Then
                        d.PercentUsed = 100 - lifeLeft(id)
                        Exit For
                    End If
                Next
            End If
        End Sub

        Private Function IsLifeName(name As String) As Boolean
            Dim n = name.ToLowerInvariant()
            Return n.Contains("life") OrElse n.Contains("wear") OrElse n.Contains("percent") OrElse n.Contains("remain")
        End Function

        Private Function AttrLevel(a As SmartAttribute) As HealthLevel
            If a.FailedNow Then Return HealthLevel.Bad
            If a.Threshold > 0 AndAlso a.Value >= 0 AndAlso a.Value <= a.Threshold Then Return HealthLevel.Bad
            If Array.IndexOf(SmartKnowledge.BadIfRawAboveZero, a.Id) >= 0 AndAlso a.Raw > 0 Then
                Return If(a.Id = 197 OrElse a.Id = 198 OrElse a.Id = 187 OrElse a.Id = 184, HealthLevel.Bad, HealthLevel.Caution)
            End If
            If a.Id = 199 AndAlso a.Raw > 0 Then Return HealthLevel.Caution
            Return HealthLevel.Good
        End Function

        ''' <summary>Total host writes in bytes from an ATA attribute, using the unit its name gives (LBAs, 32 MiB, GiB).</summary>
        Public Function WrittenFrom(id As Integer, name As String, raw As Long, blockSize As Long) As Long
            Dim n = If(name, "").ToLowerInvariant()
            If id <> 241 AndAlso id <> 246 AndAlso Not (n.Contains("host_writes") OrElse n.Contains("lbas_written") OrElse n.Contains("lifetime_writes") OrElse n.Contains("total_writes")) Then Return -1
            If n.Contains("read") Then Return -1
            Return Scale(n, raw, blockSize)
        End Function

        Public Function ReadFrom(id As Integer, name As String, raw As Long, blockSize As Long) As Long
            Dim n = If(name, "").ToLowerInvariant()
            If id <> 242 AndAlso Not (n.Contains("host_reads") OrElse n.Contains("lbas_read") OrElse n.Contains("lifetime_reads")) Then Return -1
            Return Scale(n, raw, blockSize)
        End Function

        Private Function Scale(n As String, raw As Long, blockSize As Long) As Long
            If raw <= 0 Then Return -1
            If n.Contains("32mib") Then Return raw * 32L * 1024 * 1024
            If n.Contains("gib") OrElse n.Contains("_gb") Then Return raw * 1024L * 1024 * 1024
            If n.Contains("mib") Then Return raw * 1024L * 1024
            Return raw * blockSize            ' LBAs
        End Function

        Private Function FirstNumber(text As String, fallback As Long) As Long
            If String.IsNullOrEmpty(text) Then Return fallback
            Dim i As Integer = 0
            While i < text.Length AndAlso Not Char.IsDigit(text(i))
                i += 1
            End While
            Dim j As Integer = i
            While j < text.Length AndAlso Char.IsDigit(text(j))
                j += 1
            End While
            Dim v As Long
            If j > i AndAlso Long.TryParse(text.Substring(i, j - i), NumberStyles.None, CultureInfo.InvariantCulture, v) Then Return v
            Return fallback
        End Function

        ''' <summary>Newer SATA SSDs report "Percentage Used Endurance Indicator" in the device statistics.</summary>
        Private Sub ReadDeviceStatistics(root As JsonElement, d As DiskInfo)
            Dim ds As JsonElement, pages As JsonElement
            If Not root.TryGetProperty("ata_device_statistics", ds) OrElse Not ds.TryGetProperty("pages", pages) OrElse pages.ValueKind <> JsonValueKind.Array Then Return
            For Each p In pages.EnumerateArray()
                Dim t As JsonElement
                If Not p.TryGetProperty("table", t) OrElse t.ValueKind <> JsonValueKind.Array Then Continue For
                For Each row In t.EnumerateArray()
                    Dim name = Str(row, "name")
                    Dim v = Lng(row, "value", -1)
                    If v < 0 Then Continue For
                    If name.StartsWith("Percentage Used Endurance", StringComparison.OrdinalIgnoreCase) Then d.PercentUsed = CInt(Math.Min(255, v))
                    If name.Equals("Logical Sectors Written", StringComparison.OrdinalIgnoreCase) AndAlso d.WrittenBytes < 0 Then d.WrittenBytes = v * LogicalBlockSize(root)
                    If name.Equals("Logical Sectors Read", StringComparison.OrdinalIgnoreCase) AndAlso d.ReadBytes < 0 Then d.ReadBytes = v * LogicalBlockSize(root)
                    If name.Equals("Current Temperature", StringComparison.OrdinalIgnoreCase) AndAlso d.TemperatureC < 0 AndAlso v > 0 AndAlso v < 120 Then d.TemperatureC = CInt(v)
                    If name.Equals("Highest Temperature", StringComparison.OrdinalIgnoreCase) AndAlso v > 0 AndAlso v < 150 Then d.MaxTemperatureC = CInt(v)
                Next
            Next
        End Sub

        Private Sub ReadSelfTests(root As JsonElement, d As DiskInfo)
            Dim tables As New List(Of JsonElement)
            Dim log As JsonElement, std As JsonElement, t As JsonElement
            If root.TryGetProperty("ata_smart_self_test_log", log) AndAlso log.TryGetProperty("standard", std) AndAlso std.TryGetProperty("table", t) AndAlso t.ValueKind = JsonValueKind.Array Then tables.Add(t)
            If root.TryGetProperty("nvme_self_test_log", log) AndAlso log.TryGetProperty("table", t) AndAlso t.ValueKind = JsonValueKind.Array Then tables.Add(t)
            For Each tb In tables
                For Each row In tb.EnumerateArray().Take(5)
                    Dim type = Str(Prop(row, "type"), "string")
                    If type = "" Then type = Str(Prop(row, "self_test_code"), "string")
                    Dim status = Str(Prop(row, "status"), "string")
                    If status = "" Then status = Str(Prop(row, "self_test_result"), "string")
                    Dim hours = Lng(row, "lifetime_hours", Lng(row, "power_on_hours", -1))
                    d.SelfTestLog.Add(type & ": " & status & If(hours >= 0, " (at " & hours.ToString("N0", CultureInfo.InvariantCulture) & " h)", ""))
                Next
            Next
        End Sub

        Private Function Messages(root As JsonElement) As String
            Dim sc As JsonElement, m As JsonElement
            If Not root.TryGetProperty("smartctl", sc) OrElse Not sc.TryGetProperty("messages", m) OrElse m.ValueKind <> JsonValueKind.Array Then Return ""
            Return String.Join(" ", m.EnumerateArray().Select(Function(x) Str(x, "string")).Where(Function(s) s <> ""))
        End Function

        ' ---- small JSON helpers ----
        Private Function Prop(e As JsonElement, name As String) As JsonElement
            Dim v As JsonElement
            If e.ValueKind = JsonValueKind.Object AndAlso e.TryGetProperty(name, v) Then Return v
            Return Nothing
        End Function

        Private Function Str(e As JsonElement, name As String) As String
            Dim v As JsonElement
            If e.ValueKind <> JsonValueKind.Object OrElse Not e.TryGetProperty(name, v) Then Return ""
            If v.ValueKind = JsonValueKind.String Then Return If(v.GetString(), "").Trim()
            If v.ValueKind = JsonValueKind.Number Then Return v.GetRawText()
            Return ""
        End Function

        Private Function Lng(e As JsonElement, name As String, Optional def As Long = 0) As Long
            Dim v As JsonElement
            If e.ValueKind <> JsonValueKind.Object OrElse Not e.TryGetProperty(name, v) OrElse v.ValueKind <> JsonValueKind.Number Then Return def
            Dim n As Long
            If v.TryGetInt64(n) Then Return n
            Dim dbl As Double
            If v.TryGetDouble(dbl) Then Return If(dbl > Long.MaxValue, Long.MaxValue, CLng(dbl))
            Return def
        End Function
    End Module
End Namespace
