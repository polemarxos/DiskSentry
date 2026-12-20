Option Strict On

Imports System.Collections.Generic
Imports System.Globalization

Namespace DiskSentry

    Public Enum HealthLevel
        Unknown = 0
        Good = 1
        Caution = 2
        Bad = 3
    End Enum

    ''' <summary>One SMART attribute (ATA) or one line of the NVMe health log, with a plain-language meaning.</summary>
    Public Class SmartAttribute
        Public Property Id As Integer
        Public Property Name As String = ""
        Public Property Value As Integer = -1          ' normalized (ATA), -1 when there is none
        Public Property Worst As Integer = -1
        Public Property Threshold As Integer = -1
        Public Property Raw As Long
        Public Property RawText As String = ""
        Public Property Meaning As String = ""
        Public Property Level As HealthLevel = HealthLevel.Good
        Public Property FailedNow As Boolean
    End Class

    ''' <summary>A physical disk with everything DiskSentry could find out about it (Windows storage API and/or smartctl).</summary>
    Public Class DiskInfo
        Public Property Number As Integer = -1
        Public Property Model As String = ""
        Public Property Serial As String = ""
        Public Property Firmware As String = ""
        Public Property Bus As String = ""             ' NVMe, SATA, USB, ...
        Public Property IsSsd As Boolean
        Public Property IsNvme As Boolean
        Public Property MediaKnown As Boolean          ' Windows (or smartctl) said SSD or HDD
        Public Property SizeBytes As Long
        Public Property Volumes As New List(Of String)  ' "C:", "D:"
        Public Property WindowsHealth As String = ""    ' Healthy / Warning / Unhealthy

        Public Property SmartAvailable As Boolean       ' smartctl data was read
        Public Property SmartPassed As Boolean? = Nothing
        Public Property TemperatureC As Integer = -1
        Public Property MaxTemperatureC As Integer = -1
        Public Property PowerOnHours As Long = -1
        Public Property PowerCycles As Long = -1
        Public Property UnsafeShutdowns As Long = -1
        Public Property PercentUsed As Integer = -1     ' SSD wear used (NVMe "Percentage Used"); 100 = rated life reached
        Public Property WrittenBytes As Long = -1       ' total host writes over the disk's life
        Public Property ReadBytes As Long = -1
        Public Property MediaErrors As Long = -1
        Public Property ReallocatedSectors As Long = -1
        Public Property PendingSectors As Long = -1
        Public Property UncorrectableSectors As Long = -1
        Public Property CrcErrors As Long = -1
        Public Property AvailableSpare As Integer = -1
        Public Property SpareThreshold As Integer = -1
        Public Property CriticalWarning As Integer = -1
        Public Property ReadErrorsUncorrected As Long = -1
        Public Property WriteErrorsUncorrected As Long = -1
        Public Property Attributes As New List(Of SmartAttribute)
        Public Property SelfTestLog As New List(Of String)
        Public Property SmartError As String = ""
        Public Property SmartSource As String = ""      ' "smartctl", "drive (direct)" or "" (Windows only)

        ''' <summary>Errors the disk could not correct: replaced, pending and unreadable sectors, media errors, Windows' uncorrected read/write errors. -1 when unknown.</summary>
        Public ReadOnly Property ErrorCount As Long
            Get
                Dim parts = {ReallocatedSectors, PendingSectors, UncorrectableSectors, MediaErrors, ReadErrorsUncorrected, WriteErrorsUncorrected}
                Dim known As Boolean = False
                Dim sum As Long = 0
                For Each p In parts
                    If p >= 0 Then
                        known = True
                        sum += p
                    End If
                Next
                Return If(known, sum, -1)
            End Get
        End Property

        ' worked out by HealthRules.Evaluate
        Public Property Level As HealthLevel = HealthLevel.Unknown
        Public Property Problems As New List(Of String)
        Public Property Notes As New List(Of String)

        ''' <summary>Health left in % (100 - wear used), -1 when the disk doesn't report wear (HDDs, many USB disks).</summary>
        Public ReadOnly Property HealthPercent As Integer
            Get
                If PercentUsed < 0 Then Return -1
                Return Math.Max(0, 100 - PercentUsed)
            End Get
        End Property

        ''' <summary>Stable id for the wear history (serial if there is one).</summary>
        Public ReadOnly Property Key As String
            Get
                Dim s As String = If(Serial, "").Trim()
                If s <> "" Then Return (If(Model, "").Trim() & "|" & s).ToUpperInvariant()
                Return (If(Model, "").Trim() & "|disk" & Number.ToString(CultureInfo.InvariantCulture)).ToUpperInvariant()
            End Get
        End Property

        Public ReadOnly Property KindText As String
            Get
                If IsNvme Then Return "NVMe SSD"
                If Not MediaKnown Then Return If(Bus <> "", Bus & " disk", "Disk")
                If IsSsd Then Return If(Bus <> "" AndAlso Bus <> "SATA", Bus & " SSD", "SATA SSD")
                Return If(Bus <> "" AndAlso Bus <> "SATA", Bus & " hard disk", "Hard disk")
            End Get
        End Property

        Public ReadOnly Property Title As String
            Get
                Dim v As String = If(Volumes.Count > 0, "  (" & String.Join(" ", Volumes) & ")", "")
                Return "Disk " & Number.ToString(CultureInfo.InvariantCulture) & ": " & If(Model <> "", Model, "Unknown disk") & v
            End Get
        End Property
    End Class

    ''' <summary>One day's reading of a disk's wear counters (the wear history).</summary>
    Public Class WearSample
        Public Property DiskKey As String = ""
        Public Property Day As String = ""               ' yyyy-MM-dd (local)
        Public Property HealthPercent As Integer = -1
        Public Property WrittenBytes As Long = -1
        Public Property PowerOnHours As Long = -1
        Public Property TemperatureC As Integer = -1
        Public Property Level As Integer

        Public Function DayDate() As DateTime
            Dim d As DateTime
            If DateTime.TryParseExact(Day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, d) Then Return d
            Return DateTime.MinValue
        End Function
    End Class

    ''' <summary>Bytes an app wrote/read on one disk on one day.</summary>
    Public Class AppDiskTotal
        Public Property App As String = ""               ' exe name, e.g. chrome.exe
        Public Property Path As String = ""
        Public Property Disk As Integer = -1
        Public Property Written As Long
        Public Property Read As Long
    End Class

    Public Class DayFile
        Public Property Day As String = ""
        Public Property Entries As New List(Of AppDiskTotal)
    End Class

    ''' <summary>An app's totals over a period (all disks, with the split per disk).</summary>
    Public Class AppTotal
        Public Property App As String = ""
        Public Property Path As String = ""
        Public Property Written As Long
        Public Property Read As Long
        Public Property Days As Integer                  ' days with activity
        Public Property WrittenPerDisk As New Dictionary(Of Integer, Long)
    End Class

    Public Enum Impact
        Low = 0
        Medium = 1
        High = 2
    End Enum

    Public Enum AdviceKind
        Info = 0           ' explanation only
        Command = 1        ' DiskSentry can apply (and undo) it
        Open = 2           ' opens the Windows setting / folder where the user changes it
    End Enum

    ''' <summary>A suggestion on the "Reduce writes" page.</summary>
    Public Class Advice
        Public Property Id As String = ""
        Public Property Title As String = ""
        Public Property Detail As String = ""
        Public Property Impact As Impact
        Public Property Kind As AdviceKind
        Public Property ApplyLabel As String = ""
        Public Property ApplyCommand As String = ""      ' for Command (run by cmd /c, as administrator)
        Public Property UndoCommand As String = ""
        Public Property OpenTarget As String = ""        ' for Open
        Public Property IsApplied As Boolean             ' the fix is already in place
        Public Property SavedBytes As Long               ' rough size involved (shown in the list), 0 when not known
    End Class

    Public Module Fmt
        Public Function Bytes(n As Long) As String
            If n < 0 Then Return "-"
            If n < 1024 Then Return n.ToString(CultureInfo.InvariantCulture) & " B"
            Dim units = New String() {"KB", "MB", "GB", "TB", "PB"}
            Dim v As Double = n
            Dim i As Integer = -1
            Do
                v /= 1024.0
                i += 1
            Loop While v >= 1024.0 AndAlso i < units.Length - 1
            Return v.ToString(If(v >= 100, "0", If(v >= 10, "0.0", "0.00")), CultureInfo.InvariantCulture) & " " & units(i)
        End Function

        ''' <summary>Disk makers count TB in powers of 10 (TBW ratings), so written totals use decimal TB.</summary>
        Public Function DecimalTb(n As Long) As String
            If n < 0 Then Return "-"
            Dim tb As Double = n / 1.0E+12
            If tb >= 1 Then Return tb.ToString(If(tb >= 100, "0", "0.0"), CultureInfo.InvariantCulture) & " TB"
            Return (n / 1.0E+9).ToString("0", CultureInfo.InvariantCulture) & " GB"
        End Function

        Public Function Rate(bytesPerSec As Double) As String
            If bytesPerSec <= 0 Then Return ""
            Return Bytes(CLng(Math.Round(bytesPerSec))) & "/s"
        End Function

        Public Function Days(d As Double) As String
            If Double.IsNaN(d) OrElse d < 0 Then Return "-"
            If d > 365 * 50 Then Return "more than 50 years"
            If d >= 730 Then Return (d / 365.25).ToString("0", CultureInfo.InvariantCulture) & " years"
            If d >= 365 Then Return (d / 365.25).ToString("0.0", CultureInfo.InvariantCulture) & " years"
            If d >= 60 Then Return (d / 30.44).ToString("0", CultureInfo.InvariantCulture) & " months"
            Return Math.Max(0, Math.Round(d)).ToString(CultureInfo.InvariantCulture) & " days"
        End Function

        Public Function Hours(h As Long) As String
            If h < 0 Then Return "-"
            If h < 48 Then Return h.ToString(CultureInfo.InvariantCulture) & " hours"
            Dim d As Double = h / 24.0
            If d < 365 Then Return h.ToString("N0", CultureInfo.InvariantCulture) & " h (" & Math.Round(d).ToString(CultureInfo.InvariantCulture) & " days)"
            Return h.ToString("N0", CultureInfo.InvariantCulture) & " h (" & (d / 365.25).ToString("0.0", CultureInfo.InvariantCulture) & " years)"
        End Function

        Public Function LevelText(l As HealthLevel) As String
            Select Case l
                Case HealthLevel.Good : Return "Good"
                Case HealthLevel.Caution : Return "Caution"
                Case HealthLevel.Bad : Return "Bad"
                Case Else : Return "Unknown"
            End Select
        End Function
    End Module
End Namespace
