Option Strict On

Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text.Json

Namespace DiskSentry

    ''' <summary>Daily readings of every disk's wear counters, kept in wear.json.</summary>
    Public Class WearHistory
        Public Property Samples As New List(Of WearSample)

        Public Shared Function Load(file As String) As WearHistory
            Try
                If IO.File.Exists(file) Then
                    Dim h = JsonSerializer.Deserialize(Of WearHistory)(IO.File.ReadAllText(file))
                    If h IsNot Nothing AndAlso h.Samples IsNot Nothing Then Return h
                End If
            Catch
            End Try
            Return New WearHistory()
        End Function

        Public Sub Save(file As String)
            Directory.CreateDirectory(Path.GetDirectoryName(file))
            Dim tmp As String = file & ".tmp"
            IO.File.WriteAllText(tmp, JsonSerializer.Serialize(Me))
            IO.File.Move(tmp, file, True)
        End Sub

        ''' <summary>One sample per disk per day: today's reading replaces an earlier one from the same day.</summary>
        Public Sub Record(d As DiskInfo, day As DateTime)
            If d.HealthPercent < 0 AndAlso d.WrittenBytes < 0 AndAlso d.PowerOnHours < 0 Then Return
            Dim s As New WearSample With {.DiskKey = d.Key, .Day = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                                          .HealthPercent = d.HealthPercent, .WrittenBytes = d.WrittenBytes, .PowerOnHours = d.PowerOnHours,
                                          .TemperatureC = d.TemperatureC, .Level = CInt(d.Level)}
            Samples.RemoveAll(Function(x) x.DiskKey = s.DiskKey AndAlso x.Day = s.Day)
            Samples.Add(s)
        End Sub

        Public Function ForDisk(key As String) As List(Of WearSample)
            Return Samples.Where(Function(s) s.DiskKey = key).OrderBy(Function(s) s.Day, StringComparer.Ordinal).ToList()
        End Function

        ''' <summary>The newest sample of a disk before the given day (to notice a health drop).</summary>
        Public Function PreviousOf(key As String, beforeDay As DateTime) As WearSample
            Dim d As String = beforeDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            Return Samples.Where(Function(s) s.DiskKey = key AndAlso String.CompareOrdinal(s.Day, d) < 0).OrderByDescending(Function(s) s.Day, StringComparer.Ordinal).FirstOrDefault()
        End Function
    End Class

    Public Class WearForecast
        Public Property WritesPerDay As Double = -1          ' bytes per calendar day
        Public Property WritesBasis As String = ""
        Public Property BytesPerPercent As Double = -1       ' how much writing costs 1 % of life on this disk
        Public Property DaysLeft As Double = -1
        Public Property EndDate As DateTime?
        Public Property Basis As String = ""
        Public Property Summary As String = ""
    End Class

    ''' <summary>Estimates how long an SSD lasts at the current write rate.</summary>
    Public Module WearPredictor

        ''' <param name="ratedTbw">The maker's endurance rating in bytes (TBW), 0 when unknown.</param>
        ''' <param name="ledgerPerDay">Average bytes per day DiskSentry itself saw written to this disk, -1 when unknown.</param>
        Public Function Forecast(d As DiskInfo, samples As List(Of WearSample), ratedTbw As Long, ledgerPerDay As Double, today As DateTime) As WearForecast
            Dim f As New WearForecast()

            ' 1. how much is written per day: from the disk's own counter over the recorded days (best), else from DiskSentry's record
            Dim ws = samples.Where(Function(s) s.WrittenBytes > 0).ToList()
            If ws.Count >= 2 Then
                Dim a = ws.First(), b = ws.Last()
                Dim days As Double = (b.DayDate() - a.DayDate()).TotalDays
                If days >= 1 AndAlso b.WrittenBytes >= a.WrittenBytes Then
                    f.WritesPerDay = (b.WrittenBytes - a.WrittenBytes) / days
                    f.WritesBasis = "the disk's own write counter over the last " & CInt(days) & " day(s)"
                End If
            End If
            If f.WritesPerDay < 0 AndAlso ledgerPerDay >= 0 Then
                f.WritesPerDay = ledgerPerDay
                f.WritesBasis = "what DiskSentry recorded while running"
            End If

            If Not d.IsSsd Then
                f.Summary = "Hard disks don't wear out from writing the way SSDs do; watch the sector counters and the surface scan instead."
                Return f
            End If

            ' 2. what 1 % of life costs: from this disk's history (written / used %), else from the rated TBW
            If d.PercentUsed >= 1 AndAlso d.WrittenBytes > 0 Then
                f.BytesPerPercent = d.WrittenBytes / d.PercentUsed
                f.Basis = Fmt.DecimalTb(d.WrittenBytes) & " written so far used " & d.PercentUsed & " % of its life"
            ElseIf ratedTbw > 0 Then
                f.BytesPerPercent = ratedTbw / 100.0
                f.Basis = "the rated endurance of " & Fmt.DecimalTb(ratedTbw)
            End If

            Dim left As Integer = If(d.HealthPercent >= 0, d.HealthPercent, If(ratedTbw > 0 AndAlso d.WrittenBytes >= 0, CInt(Math.Max(0, 100 - d.WrittenBytes * 100.0 / ratedTbw)), -1))
            If f.BytesPerPercent > 0 AndAlso f.WritesPerDay > 0 AndAlso left >= 0 Then
                f.DaysLeft = left * f.BytesPerPercent / f.WritesPerDay
                If f.DaysLeft < 365 * 200 Then f.EndDate = today.Date.AddDays(f.DaysLeft)
                f.Summary = "At " & Fmt.Bytes(CLng(f.WritesPerDay)) & " per day, the rated life lasts about " & Fmt.Days(f.DaysLeft) &
                            If(f.EndDate.HasValue AndAlso f.DaysLeft < 365 * 50, " more (around " & f.EndDate.Value.ToString("MMMM yyyy", CultureInfo.InvariantCulture) & ")", " more") &
                            ". Based on " & f.Basis & "."
            ElseIf f.WritesPerDay = 0 Then
                f.Summary = "Nothing was written in the recorded period, so there is no wear to project."
            ElseIf f.WritesPerDay < 0 Then
                f.Summary = "Not enough history yet. Keep DiskSentry running (or in the tray) for a day or two and the estimate appears here."
            ElseIf d.PercentUsed = 0 Then
                f.Summary = "Wear is still at 0 %, so there's no wear rate to project from yet. Enter the SSD's rated TBW (from the maker's spec sheet) to get an estimate now."
            Else
                f.Summary = "This SSD doesn't report its wear. Enter its rated TBW (from the maker's spec sheet) to get an estimate."
            End If
            Return f
        End Function
    End Module
End Namespace
