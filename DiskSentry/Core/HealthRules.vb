Option Strict On

Imports System.Globalization

Namespace DiskSentry

    ''' <summary>Turns a disk's counters into Good / Caution / Bad with the reasons in plain words.</summary>
    Public Module HealthRules

        Public Const HotNvme As Integer = 70
        Public Const HotSata As Integer = 60

        Public Sub Evaluate(d As DiskInfo)
            d.Problems.Clear()
            d.Notes.Clear()
            Dim bad As Boolean = False, caution As Boolean = False
            Dim say = Sub(isBad As Boolean, text As String)
                          If isBad Then bad = True Else caution = True
                          d.Problems.Add(text)
                      End Sub

            If d.SmartPassed.HasValue AndAlso Not d.SmartPassed.Value Then
                say(True, "The disk's own SMART self-check FAILED. It expects to fail soon - copy your data off it now and replace it.")
            End If
            If d.CriticalWarning > 0 Then
                say(True, "The SSD reports a critical warning (" & CriticalText(d.CriticalWarning) & "). Back up now.")
            End If
            If d.AvailableSpare >= 0 AndAlso d.SpareThreshold > 0 AndAlso d.AvailableSpare <= d.SpareThreshold Then
                say(True, "Spare space is used up (" & d.AvailableSpare & " % left, limit " & d.SpareThreshold & " %). The SSD is near the end of its life.")
            End If
            Dim h As Integer = d.HealthPercent
            If h >= 0 Then
                If h <= 10 Then
                    say(True, "Only " & h & " % of the rated life is left. Plan a replacement and keep backups current.")
                ElseIf h <= 30 Then
                    say(False, h & " % of the rated life is left. Fine for now, but watch the wear graph.")
                End If
            End If
            If d.MediaErrors > 0 Then say(True, d.MediaErrors.ToString("N0", CultureInfo.InvariantCulture) & " data error(s) the SSD could not correct. Some data was lost or damaged - back up now.")
            If d.UncorrectableSectors > 0 Then say(True, d.UncorrectableSectors.ToString("N0", CultureInfo.InvariantCulture) & " unreadable sector(s). Back up now, then run a surface scan.")
            If d.PendingSectors > 0 Then say(True, d.PendingSectors.ToString("N0", CultureInfo.InvariantCulture) & " unstable sector(s) waiting to be checked. Back up and run a surface scan.")
            If d.ReallocatedSectors > 0 Then
                If d.ReallocatedSectors >= 100 Then
                    say(True, d.ReallocatedSectors.ToString("N0", CultureInfo.InvariantCulture) & " sectors were replaced by spares - a lot. The disk is wearing out.")
                Else
                    say(False, d.ReallocatedSectors.ToString("N0", CultureInfo.InvariantCulture) & " sector(s) were replaced by spares. Watch whether the number grows.")
                End If
            End If
            If d.ReadErrorsUncorrected > 0 OrElse d.WriteErrorsUncorrected > 0 Then
                say(False, "Windows counted " & Math.Max(0, d.ReadErrorsUncorrected) + Math.Max(0, d.WriteErrorsUncorrected) & " uncorrected read/write error(s) on this disk.")
            End If
            If d.CrcErrors > 0 Then
                say(False, d.CrcErrors.ToString("N0", CultureInfo.InvariantCulture) & " transfer (CRC) error(s). Usually a loose or bad SATA cable, not the disk itself - reseat or replace the cable.")
            End If
            For Each a In d.Attributes
                If a.FailedNow AndAlso a.Level = HealthLevel.Bad AndAlso Not d.Problems.Exists(Function(p) p.Contains(a.Name)) Then
                    say(True, "SMART attribute """ & a.Name & """ is below the maker's failure threshold.")
                End If
            Next
            If d.TemperatureC > 0 Then
                Dim limit As Integer = If(d.IsNvme, HotNvme, HotSata)
                If d.TemperatureC >= limit + 10 Then
                    say(True, "Very hot: " & d.TemperatureC & " °C. Heat shortens life and slows the disk - improve cooling (heatsink, airflow).")
                ElseIf d.TemperatureC >= limit Then
                    say(False, "Running warm: " & d.TemperatureC & " °C. Consider a heatsink or better airflow.")
                End If
            End If
            If d.WindowsHealth.Equals("Unhealthy", StringComparison.OrdinalIgnoreCase) Then say(True, "Windows reports this disk as unhealthy.")
            If d.WindowsHealth.Equals("Warning", StringComparison.OrdinalIgnoreCase) Then say(False, "Windows reports a warning for this disk.")

            If d.UnsafeShutdowns > 50 AndAlso d.PowerCycles > 0 AndAlso d.UnsafeShutdowns * 5 > d.PowerCycles Then
                d.Notes.Add("Many unsafe shutdowns (" & d.UnsafeShutdowns.ToString("N0", CultureInfo.InvariantCulture) & "): power cuts or holding the power button. Shut down normally when you can.")
            End If
            If d.IsSsd AndAlso d.WrittenBytes > 0 AndAlso d.PowerOnHours > 24 * 30 Then
                Dim perDay As Double = d.WrittenBytes / (d.PowerOnHours / 24.0)
                d.Notes.Add("On average " & Fmt.Bytes(CLng(perDay)) & " written per powered-on day over the disk's life.")
            End If
            If Not d.SmartAvailable AndAlso h < 0 AndAlso d.TemperatureC < 0 Then
                d.Notes.Add("No SMART details yet. Click ""Get full SMART"" to add smartctl (free, from smartmontools) - it reads far more than Windows shows.")
            End If

            Dim hasData As Boolean = d.SmartAvailable OrElse h >= 0 OrElse d.WindowsHealth <> "" OrElse d.TemperatureC > 0
            d.Level = If(bad, HealthLevel.Bad, If(caution, HealthLevel.Caution, If(hasData, HealthLevel.Good, HealthLevel.Unknown)))
        End Sub

        Public Function CriticalText(bits As Integer) As String
            Dim parts As New Collections.Generic.List(Of String)
            If (bits And 1) <> 0 Then parts.Add("spare space low")
            If (bits And 2) <> 0 Then parts.Add("temperature out of range")
            If (bits And 4) <> 0 Then parts.Add("reliability degraded by errors")
            If (bits And 8) <> 0 Then parts.Add("switched to read-only")
            If (bits And 16) <> 0 Then parts.Add("backup power failed")
            If (bits And 32) <> 0 Then parts.Add("persistent memory read-only")
            Return If(parts.Count = 0, "code " & bits, String.Join(", ", parts))
        End Function
    End Module
End Namespace
