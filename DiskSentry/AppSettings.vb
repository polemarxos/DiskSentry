Option Strict On

Imports System.Collections.Generic
Imports System.IO
Imports System.Text.Json

Namespace DiskSentry

    ''' <summary>Settings, saved in %AppData%\DiskSentry\settings.json.</summary>
    Public Class AppSettings
        Public Property Theme As Integer = 0                 ' 0 follow Windows, 1 light, 2 dark
        Public Property CheckForUpdates As Boolean = True
        Public Property MonitorWrites As Boolean = True      ' record which apps write (needs the kernel trace)
        Public Property CloseToTray As Boolean = True        ' the X button keeps DiskSentry running in the tray
        Public Property StartWithWindows As Boolean = False
        Public Property AlertsEnabled As Boolean = False
        Public Property AlertAppGbPerHour As Double = 5      ' one app writes more than this in an hour
        Public Property AlertDiskGbPerDay As Double = 100    ' one disk gets more than this in a day
        Public Property AlertHealthDrop As Boolean = True    ' health % went down, or the disk became Caution/Bad
        Public Property AlertTemperature As Integer = 0      ' °C, 0 = off
        Public Property AlertIgnoreApps As New List(Of String)       ' programs that never raise write alerts
        Public Property AlertIgnoreDisks As New List(Of String)      ' disk keys (model|serial) that never raise write alerts
        Public Property KeepHistoryDays As Integer = 400
        Public Property HideSystem As Boolean = True        ' leave Windows' own "System" writes out of "What writes"
        Public Property WritersRange As Integer = 1          ' 0 live, 1 today, 2 7 days, 3 30 days, 4 12 months
        Public Property RatedTbw As New Dictionary(Of String, Double)   ' disk key -> rated TBW in TB (entered by the user)

        Public Shared Function DataFolder() As String
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiskSentry")
        End Function

        ''' <summary>Downloaded helper programs (smartctl) live in "tools" next to DiskSentry.exe.</summary>
        Public Shared Function ToolsFolder() As String
            Return Path.Combine(Path.GetDirectoryName(Environment.ProcessPath), "tools")
        End Function

        Private Shared Function FilePath() As String
            Return Path.Combine(DataFolder(), "settings.json")
        End Function

        Public Shared Function Load() As AppSettings
            Try
                If File.Exists(FilePath()) Then
                    Dim s = JsonSerializer.Deserialize(Of AppSettings)(File.ReadAllText(FilePath()))
                    If s IsNot Nothing Then
                        If s.RatedTbw Is Nothing Then s.RatedTbw = New Dictionary(Of String, Double)
                        If s.AlertIgnoreApps Is Nothing Then s.AlertIgnoreApps = New List(Of String)
                        If s.AlertIgnoreDisks Is Nothing Then s.AlertIgnoreDisks = New List(Of String)
                        s.KeepHistoryDays = Math.Max(30, Math.Min(3650, s.KeepHistoryDays))
                        s.WritersRange = Math.Max(0, Math.Min(4, s.WritersRange))
                        s.AlertAppGbPerHour = Math.Max(0.1, Math.Min(1000, s.AlertAppGbPerHour))
                        s.AlertDiskGbPerDay = Math.Max(1, Math.Min(100000, s.AlertDiskGbPerDay))
                        s.AlertTemperature = Math.Max(0, Math.Min(100, s.AlertTemperature))
                        Return s
                    End If
                End If
            Catch ex As Exception
                Log.Write("Could not read settings", ex)
            End Try
            Return New AppSettings()
        End Function

        Public Sub Save()
            Try
                Directory.CreateDirectory(DataFolder())
                File.WriteAllText(FilePath(), JsonSerializer.Serialize(Me, New JsonSerializerOptions With {.WriteIndented = True}))
            Catch ex As Exception
                Log.Write("Could not save settings", ex)
            End Try
        End Sub

        Public Function RatedTbwBytes(diskKey As String) As Long
            Dim v As Double = 0
            If RatedTbw IsNot Nothing AndAlso RatedTbw.TryGetValue(diskKey, v) AndAlso v > 0 Then Return CLng(v * 1.0E+12)
            Return 0
        End Function
    End Class
End Namespace
