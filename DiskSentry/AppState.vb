Option Strict On

Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks

Namespace DiskSentry

    ''' <summary>Everything DiskSentry knows, shared by the pages. Changed events are raised on the UI thread.</summary>
    Public Class AppState
        Public Property Settings As AppSettings = AppSettings.Load()
        Public Property Disks As New List(Of DiskInfo)
        Public Property Volumes As New List(Of VolumeInfo)
        Public Property Advice As New List(Of Advice)
        Public Property DisksLoaded As Boolean
        Public Property AdviceLoaded As Boolean

        Public ReadOnly Property Wear As WearHistory
        Public ReadOnly Property History As WriteHistoryStore
        Public ReadOnly Property Ledger As New WriteLedger()
        Public ReadOnly Property Live As New IoAggregator()
        Public ReadOnly Property Alerts As New AlertTracker()
        Public ReadOnly Property Monitor As WriteMonitor
        Public Property MonitorSince As DateTime?

        Public Event DisksChanged As EventHandler
        Public Event AdviceChanged As EventHandler

        Private ReadOnly _loadLock As New SemaphoreSlim(1)

        Public Sub New()
            Wear = WearHistory.Load(WearFile())
            History = New WriteHistoryStore(Path.Combine(AppSettings.DataFolder(), "history"))
            Monitor = New WriteMonitor(Live, Ledger, Alerts)
        End Sub

        Private Shared Function WearFile() As String
            Return Path.Combine(AppSettings.DataFolder(), "wear.json")
        End Function

        ' ---------------- disks ----------------

        ''' <summary>Reads all disks (Windows + smartctl), records today's wear sample, and returns alert texts for disks that got worse.</summary>
        Public Async Function LoadDisksAsync() As Task(Of List(Of String))
            Dim warnings As New List(Of String)
            Await _loadLock.WaitAsync()
            Try
                Dim list = Await Task.Run(Function() DiskQueries.ReadWindows())
                Await DiskQueries.EnrichAsync(list, CancellationToken.None)
                Dim vols = Await Task.Run(Function() DiskQueries.ReadVolumes(list))
                Dim today = DateTime.Today
                For Each d In list
                    Dim prev = Wear.PreviousOf(d.Key, today)
                    If prev IsNot Nothing Then
                        If d.HealthPercent >= 0 AndAlso prev.HealthPercent >= 0 AndAlso d.HealthPercent < prev.HealthPercent Then
                            warnings.Add(d.Title & ": health dropped from " & prev.HealthPercent & " % to " & d.HealthPercent & " %.")
                        End If
                        If CInt(d.Level) > prev.Level AndAlso d.Level >= HealthLevel.Caution Then
                            warnings.Add(d.Title & " is now """ & Fmt.LevelText(d.Level) & """: " & If(d.Problems.Count > 0, d.Problems(0), ""))
                        End If
                    End If
                    Wear.Record(d, today)
                Next
                Try
                    Wear.Save(WearFile())
                Catch ex As Exception
                    Log.Write("Could not save the wear history", ex)
                End Try
                Disks = list
                Volumes = vols
                DisksLoaded = True
                RaiseEvent DisksChanged(Me, EventArgs.Empty)
            Catch ex As Exception
                Log.Write("Reading the disks failed", ex)
            Finally
                _loadLock.Release()
            End Try
            Return warnings
        End Function

        Public Function DiskByNumber(n As Integer) As DiskInfo
            Return Disks.FirstOrDefault(Function(d) d.Number = n)
        End Function

        Public Function DiskName(n As Integer) As String
            Dim d = DiskByNumber(n)
            If d Is Nothing Then Return "Disk " & n
            Return "Disk " & n & If(d.Volumes.Count > 0, " (" & String.Join(" ", d.Volumes) & ")", "")
        End Function

        ''' <summary>The programs and disks the user excluded from write alerts (disks are kept by serial, so new drive letters don't matter).</summary>
        Public Function AlertFilter() As AlertFilter
            Dim f As New AlertFilter()
            For Each a In Settings.AlertIgnoreApps
                f.IgnoredApps.Add(a)
            Next
            For Each d In Disks
                If Settings.AlertIgnoreDisks.Contains(d.Key, StringComparer.OrdinalIgnoreCase) Then f.IgnoredDisks.Add(d.Number)
            Next
            Return f
        End Function

        Public Function Forecast(d As DiskInfo) As WearForecast
            Dim days = History.Days(DateTime.Today.AddDays(-29), DateTime.Today)
            Return WearPredictor.Forecast(d, Wear.ForDisk(d.Key), Settings.RatedTbwBytes(d.Key), WriteHistoryStore.AveragePerDay(days, d.Number), DateTime.Today)
        End Function

        ' ---------------- write history ----------------

        Public Function StartMonitor() As Boolean
            If Monitor.IsRunning Then Return True
            Dim ok = Monitor.Start()
            If ok Then MonitorSince = DateTime.Now
            Return ok
        End Function

        Public Sub StopMonitor()
            Monitor.Stop()
            FlushHistory()
            MonitorSince = Nothing
        End Sub

        ''' <summary>Moves what was recorded into today's history file.</summary>
        Public Sub FlushHistory()
            Dim items = Ledger.Take()
            If items.Count = 0 Then Return
            Try
                History.Merge(DateTime.Now, items)
            Catch ex As Exception
                Log.Write("Could not save the write history", ex)
                Ledger.Restore(items)
            End Try
        End Sub

        ''' <summary>The last n days of history (flushes first, so today is current).</summary>
        Public Function LastDays(n As Integer) As List(Of DayFile)
            FlushHistory()
            Return History.Days(DateTime.Today.AddDays(-(n - 1)), DateTime.Today)
        End Function

        Public Shared Function DaysWithData(days As List(Of DayFile)) As Integer
            Return days.Where(Function(d) d.Entries.Count > 0).Count()
        End Function

        ' ---------------- suggestions ----------------

        Public Async Function LoadAdviceAsync() As Task
            Dim days = LastDays(7)
            Dim top = WriteHistoryStore.Totals(days)
            Dim n = DaysWithData(days)
            Dim disks = Me.Disks
            Dim facts = Await Task.Run(Function() SystemScan.Collect(disks, top, n))
            Advice = Advisor.Build(facts)
            AdviceLoaded = True
            RaiseEvent AdviceChanged(Me, EventArgs.Empty)
        End Function
    End Class
End Namespace
