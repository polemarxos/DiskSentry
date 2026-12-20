Option Strict On

Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text.Json

Namespace DiskSentry

    ''' <summary>
    ''' Collects how much each app wrote and read on each disk (fed by the kernel trace on a background thread). Flush() moves
    ''' the counts into the day file of the history store.
    ''' </summary>
    Public Class WriteLedger
        Private ReadOnly _lock As New Object()
        Private ReadOnly _pending As New Dictionary(Of String, AppDiskTotal)(StringComparer.OrdinalIgnoreCase)

        Public Sub Add(app As String, path As String, disk As Integer, isWrite As Boolean, bytes As Long)
            If bytes <= 0 Then Return
            If String.IsNullOrEmpty(app) Then app = "(unknown)"
            Dim key As String = app & "|" & disk.ToString(CultureInfo.InvariantCulture)
            SyncLock _lock
                Dim t As AppDiskTotal = Nothing
                If Not _pending.TryGetValue(key, t) Then
                    t = New AppDiskTotal With {.App = app, .Disk = disk, .Path = If(path, "")}
                    _pending(key) = t
                ElseIf t.Path = "" AndAlso Not String.IsNullOrEmpty(path) Then
                    t.Path = path
                End If
                If isWrite Then t.Written += bytes Else t.Read += bytes
            End SyncLock
        End Sub

        ''' <summary>Takes everything collected since the last call.</summary>
        Public Function Take() As List(Of AppDiskTotal)
            SyncLock _lock
                Dim l = _pending.Values.ToList()
                _pending.Clear()
                Return l
            End SyncLock
        End Function

        ''' <summary>Puts counts back (when saving failed), so nothing is lost.</summary>
        Public Sub Restore(items As IEnumerable(Of AppDiskTotal))
            For Each t In items
                Add(t.App, t.Path, t.Disk, True, t.Written)
                Add(t.App, t.Path, t.Disk, False, t.Read)
            Next
        End Sub
    End Class

    ''' <summary>The history of writes per app and disk: one JSON file per day in the history folder.</summary>
    Public Class WriteHistoryStore
        Private ReadOnly _folder As String
        Private ReadOnly _cache As New Dictionary(Of String, DayFile)(StringComparer.Ordinal)

        Public Sub New(folder As String)
            _folder = folder
        End Sub

        Public ReadOnly Property Folder As String
            Get
                Return _folder
            End Get
        End Property

        Private Function FileOf(day As String) As String
            Return Path.Combine(_folder, day & ".json")
        End Function

        Public Shared Function DayKey(d As DateTime) As String
            Return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        End Function

        Public Function LoadDay(day As String) As DayFile
            Dim f As DayFile = Nothing
            If _cache.TryGetValue(day, f) Then Return f
            f = New DayFile With {.Day = day}
            Try
                Dim p = FileOf(day)
                If File.Exists(p) Then
                    Dim got = JsonSerializer.Deserialize(Of DayFile)(File.ReadAllText(p))
                    If got IsNot Nothing AndAlso got.Entries IsNot Nothing Then f = got
                End If
            Catch
            End Try
            ' today's file keeps changing; older days are final and can stay cached
            If day <> DayKey(DateTime.Now) Then _cache(day) = f
            Return f
        End Function

        ''' <summary>Adds counts to a day and saves it.</summary>
        Public Sub Merge(day As DateTime, items As List(Of AppDiskTotal))
            If items.Count = 0 Then Return
            Dim key = DayKey(day)
            _cache.Remove(key)
            Dim f = LoadDay(key)
            Merge(f, items)
            Directory.CreateDirectory(_folder)
            Dim p = FileOf(key)
            File.WriteAllText(p & ".tmp", JsonSerializer.Serialize(f))
            File.Move(p & ".tmp", p, True)
            _cache.Remove(key)
        End Sub

        Public Shared Sub Merge(f As DayFile, items As IEnumerable(Of AppDiskTotal))
            For Each it In items
                Dim e = f.Entries.FirstOrDefault(Function(x) x.Disk = it.Disk AndAlso String.Equals(x.App, it.App, StringComparison.OrdinalIgnoreCase))
                If e Is Nothing Then
                    f.Entries.Add(New AppDiskTotal With {.App = it.App, .Path = it.Path, .Disk = it.Disk, .Written = it.Written, .Read = it.Read})
                Else
                    e.Written += it.Written
                    e.Read += it.Read
                    If e.Path = "" Then e.Path = it.Path
                End If
            Next
        End Sub

        ''' <summary>Days from first to last (inclusive), newest last.</summary>
        Public Function Days(first As DateTime, last As DateTime) As List(Of DayFile)
            Dim l As New List(Of DayFile)
            Dim d = first.Date
            While d <= last.Date
                l.Add(LoadDay(DayKey(d)))
                d = d.AddDays(1)
            End While
            Return l
        End Function

        ''' <summary>Totals per app over the days (optionally one disk only, -1 = all), most written first.</summary>
        Public Shared Function Totals(days As IEnumerable(Of DayFile), Optional disk As Integer = -1) As List(Of AppTotal)
            Dim map As New Dictionary(Of String, AppTotal)(StringComparer.OrdinalIgnoreCase)
            For Each df In days
                Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                For Each e In df.Entries
                    If disk >= 0 AndAlso e.Disk <> disk Then Continue For
                    Dim t As AppTotal = Nothing
                    If Not map.TryGetValue(e.App, t) Then
                        t = New AppTotal With {.App = e.App, .Path = e.Path}
                        map(e.App) = t
                    End If
                    If t.Path = "" Then t.Path = e.Path
                    t.Written += e.Written
                    t.Read += e.Read
                    Dim cur As Long = 0
                    t.WrittenPerDisk.TryGetValue(e.Disk, cur)
                    t.WrittenPerDisk(e.Disk) = cur + e.Written
                    If seen.Add(e.App) Then t.Days += 1
                Next
            Next
            Return map.Values.OrderByDescending(Function(x) x.Written).ThenByDescending(Function(x) x.Read).ToList()
        End Function

        ''' <summary>Bytes written per day to one disk (-1 = all), for the daily bar chart.</summary>
        Public Shared Function DailyWritten(days As IEnumerable(Of DayFile), Optional disk As Integer = -1) As List(Of KeyValuePair(Of String, Long))
            Return days.Select(Function(df) New KeyValuePair(Of String, Long)(df.Day, df.Entries.Where(Function(e) disk < 0 OrElse e.Disk = disk).Sum(Function(e) e.Written))).ToList()
        End Function

        ''' <summary>Average bytes written per day to a disk over the recorded days that have data (-1 when there are none).</summary>
        Public Shared Function AveragePerDay(days As IEnumerable(Of DayFile), disk As Integer) As Double
            Dim withData = days.Where(Function(df) df.Entries.Count > 0).ToList()
            If withData.Count = 0 Then Return -1
            Return withData.Average(Function(df) CDbl(df.Entries.Where(Function(e) e.Disk = disk).Sum(Function(e) e.Written)))
        End Function

        ''' <summary>Deletes the whole write history.</summary>
        Public Sub Clear()
            _cache.Clear()
            If Not Directory.Exists(_folder) Then Return
            For Each f In Directory.GetFiles(_folder, "*.json")
                File.Delete(f)
            Next
        End Sub

        ''' <summary>Deletes day files older than keepDays.</summary>
        Public Sub Prune(keepDays As Integer, today As DateTime)
            Try
                If Not Directory.Exists(_folder) Then Return
                Dim cutoff As String = DayKey(today.AddDays(-Math.Max(7, keepDays)))
                For Each f In Directory.GetFiles(_folder, "????-??-??.json")
                    If String.CompareOrdinal(Path.GetFileNameWithoutExtension(f), cutoff) < 0 Then File.Delete(f)
                Next
            Catch
            End Try
        End Sub
    End Class

    ''' <summary>Rolling one-hour write totals per app, for the tray alerts.</summary>
    Public Class AlertTracker
        Private ReadOnly _lock As New Object()
        Private ReadOnly _minutes As New Dictionary(Of String, Dictionary(Of Long, Long))(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _lastAlert As New Dictionary(Of String, Long)(StringComparer.OrdinalIgnoreCase)

        Public Sub Add(app As String, bytes As Long, utcTicks As Long)
            If bytes <= 0 OrElse String.IsNullOrEmpty(app) Then Return
            Dim minute As Long = utcTicks \ TimeSpan.TicksPerMinute
            SyncLock _lock
                Dim m As Dictionary(Of Long, Long) = Nothing
                If Not _minutes.TryGetValue(app, m) Then
                    m = New Dictionary(Of Long, Long)
                    _minutes(app) = m
                End If
                Dim cur As Long = 0
                m.TryGetValue(minute, cur)
                m(minute) = cur + bytes
            End SyncLock
        End Sub

        Public Function LastHour(app As String, nowUtcTicks As Long) As Long
            Dim since As Long = nowUtcTicks \ TimeSpan.TicksPerMinute - 59
            SyncLock _lock
                Dim m As Dictionary(Of Long, Long) = Nothing
                If Not _minutes.TryGetValue(app, m) Then Return 0
                Return m.Where(Function(kv) kv.Key >= since).Sum(Function(kv) kv.Value)
            End SyncLock
        End Function

        ''' <summary>Apps that wrote more than limit in the last hour and weren't reported in the last cooldownHours. Marks them as reported.</summary>
        Public Function TakeOverLimit(limit As Long, nowUtcTicks As Long, cooldownHours As Integer) As List(Of KeyValuePair(Of String, Long))
            Dim res As New List(Of KeyValuePair(Of String, Long))
            If limit <= 0 Then Return res
            Dim since As Long = nowUtcTicks \ TimeSpan.TicksPerMinute - 59
            SyncLock _lock
                For Each kv In _minutes.ToList()
                    ' forget minutes older than an hour
                    For Each old In kv.Value.Keys.Where(Function(k) k < since).ToList()
                        kv.Value.Remove(old)
                    Next
                    If kv.Value.Count = 0 Then _minutes.Remove(kv.Key) : Continue For
                    Dim sum As Long = kv.Value.Values.Sum()
                    If sum < limit Then Continue For
                    Dim last As Long = 0
                    If _lastAlert.TryGetValue(kv.Key, last) AndAlso nowUtcTicks - last < cooldownHours * TimeSpan.TicksPerHour Then Continue For
                    _lastAlert(kv.Key) = nowUtcTicks
                    res.Add(New KeyValuePair(Of String, Long)(kv.Key, sum))
                Next
            End SyncLock
            Return res.OrderByDescending(Function(x) x.Value).ToList()
        End Function
    End Class
End Namespace
