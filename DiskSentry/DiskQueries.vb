Option Strict Off

Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Management
Imports System.Threading
Imports System.Threading.Tasks

Namespace DiskSentry

    ''' <summary>A drive letter, for the "Check &amp; repair" page.</summary>
    Public Class VolumeInfo
        Public Property Letter As String = ""          ' "C:"
        Public Property Label As String = ""
        Public Property FileSystem As String = ""
        Public Property SizeBytes As Long
        Public Property FreeBytes As Long
        Public Property DiskNumber As Integer = -1
        Public Property IsSsd As Boolean
        Public Property IsSystem As Boolean
    End Class

    ''' <summary>Reads the disks from the Windows storage API and, when available, smartctl.</summary>
    Public Module DiskQueries

        Private Const StorageNs As String = "root\Microsoft\Windows\Storage"

        Private Function Busname(code As Integer) As String
            Select Case code
                Case 17 : Return "NVMe"
                Case 11 : Return "SATA"
                Case 7 : Return "USB"
                Case 3 : Return "ATA"
                Case 8 : Return "RAID"
                Case 10 : Return "SAS"
                Case 1 : Return "SCSI"
                Case 12 : Return "SD"
                Case 13 : Return "MMC"
                Case 15 : Return "Virtual"
                Case 16 : Return "Storage Spaces"
                Case Else : Return ""
            End Select
        End Function

        Private Function I(o As Object, Optional def As Long = -1) As Long
            If o Is Nothing Then Return def
            Try
                Return Convert.ToInt64(o)
            Catch
                Return def
            End Try
        End Function

        Private Function S(o As Object) As String
            Return If(o Is Nothing, "", o.ToString().Trim())
        End Function

        ''' <summary>Drive letters per disk number.</summary>
        Public Function LettersByDisk() As Dictionary(Of Integer, List(Of String))
            Dim map As New Dictionary(Of Integer, List(Of String))
            Try
                Using q As New ManagementObjectSearcher(StorageNs, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition")
                    For Each p As ManagementObject In q.Get()
                        Dim ch = I(p("DriveLetter"), 0)
                        If ch <= 0 Then Continue For
                        Dim dn = CInt(I(p("DiskNumber")))
                        If Not map.ContainsKey(dn) Then map(dn) = New List(Of String)
                        map(dn).Add(ChrW(CInt(ch)) & ":")
                    Next
                End Using
            Catch ex As Exception
                Log.Write("Could not read partitions", ex)
            End Try
            For Each l In map.Values
                l.Sort(StringComparer.OrdinalIgnoreCase)
            Next
            Return map
        End Function

        ''' <summary>All physical disks with Windows' view of them (no smartctl yet).</summary>
        Public Function ReadWindows() As List(Of DiskInfo)
            Dim list As New List(Of DiskInfo)
            Dim letters = LettersByDisk()
            Try
                Using q As New ManagementObjectSearcher(StorageNs, "SELECT * FROM MSFT_PhysicalDisk")
                    For Each pd As ManagementObject In q.Get()
                        Dim d As New DiskInfo()
                        Dim num As Integer
                        If Not Integer.TryParse(S(pd("DeviceId")), num) Then Continue For
                        d.Number = num
                        d.Model = S(pd("FriendlyName"))
                        d.Serial = S(pd("SerialNumber"))
                        d.Firmware = S(pd("FirmwareVersion"))
                        d.SizeBytes = I(pd("Size"), 0)
                        d.Bus = Busname(CInt(I(pd("BusType"), 0)))
                        d.IsNvme = (d.Bus = "NVMe")
                        Dim media = I(pd("MediaType"), 0)
                        If media = 4 OrElse media = 5 OrElse d.IsNvme Then
                            d.IsSsd = True : d.MediaKnown = True
                        ElseIf media = 3 Then
                            d.IsSsd = False : d.MediaKnown = True
                        End If
                        Select Case I(pd("HealthStatus"), 5)
                            Case 0 : d.WindowsHealth = "Healthy"
                            Case 1 : d.WindowsHealth = "Warning"
                            Case 2 : d.WindowsHealth = "Unhealthy"
                        End Select
                        If letters.ContainsKey(num) Then d.Volumes.AddRange(letters(num))
                        ReadReliability(pd, d)
                        list.Add(d)
                    Next
                End Using
            Catch ex As Exception
                Log.Write("Could not read the physical disks", ex)
            End Try
            Return list.OrderBy(Function(x) x.Number).ToList()
        End Function

        ''' <summary>Wear, temperature and error counters Windows keeps per disk (Get-StorageReliabilityCounter).</summary>
        Private Sub ReadReliability(pd As ManagementObject, d As DiskInfo)
            Try
                For Each rc As ManagementObject In pd.GetRelated("MSFT_StorageReliabilityCounter")
                    Dim wear = I(rc("Wear"))
                    ' many SATA disks report 0 here without really knowing; only trust it for NVMe or when above 0
                    If wear > 0 OrElse (wear = 0 AndAlso d.IsNvme) Then d.PercentUsed = CInt(wear)
                    Dim t = I(rc("Temperature"))
                    If t > 0 AndAlso t < 150 Then d.TemperatureC = CInt(t)
                    Dim tm = I(rc("TemperatureMax"))
                    If tm > 0 AndAlso tm < 150 Then d.MaxTemperatureC = CInt(tm)
                    Dim poh = I(rc("PowerOnHours"))
                    If poh > 0 Then d.PowerOnHours = poh
                    Dim ss = I(rc("StartStopCycleCount"))
                    If ss > 0 Then d.PowerCycles = ss
                    d.ReadErrorsUncorrected = I(rc("ReadErrorsUncorrected"))
                    d.WriteErrorsUncorrected = I(rc("WriteErrorsUncorrected"))
                    Exit For
                Next
            Catch ex As Exception
                Log.Write("No reliability counters for disk " & d.Number & ": " & ex.Message)
            End Try
        End Sub

        ''' <summary>The smartctl "-d" type to try for a disk.</summary>
        Public Function DeviceTypeFor(d As DiskInfo) As String
            If d.Bus = "USB" Then Return "sat"
            Return ""
        End Function

        ''' <summary>Adds smartctl's data to the disks (when smartctl is there), then works out each disk's health.</summary>
        Public Async Function EnrichAsync(disks As List(Of DiskInfo), ct As CancellationToken) As Task
            Dim haveTool As Boolean = SmartTool.Find() <> ""
            For Each d In disks
                ' 1. straight from the drive (NVMe health log / ATA SMART), no extra tool needed
                Dim winWear As Integer = d.PercentUsed
                Dim disk As DiskInfo = d
                Dim direct As Boolean = Await Task.Run(Function() DirectSmart.Read(disk))
                ' 2. smartctl, when there: knows each model's units and names, and the self-test log
                If haveTool Then
                    Dim keepAttrs = d.Attributes.ToList()
                    Dim keepW = d.WrittenBytes, keepR = d.ReadBytes, keepPu = d.PercentUsed
                    Dim model = d.Model
                    Try
                        d.Attributes.Clear()
                        d.WrittenBytes = -1 : d.ReadBytes = -1
                        If Not d.IsNvme Then d.PercentUsed = winWear
                        Dim ok = SmartParser.Apply(Await SmartTool.ReadAsync(d.Number, DeviceTypeFor(d), ct), d)
                        If Not ok AndAlso d.Bus = "NVMe" Then ok = SmartParser.Apply(Await SmartTool.ReadAsync(d.Number, "nvme", ct), d)
                        If Not ok AndAlso d.Bus = "USB" Then ok = SmartParser.Apply(Await SmartTool.ReadAsync(d.Number, "", ct), d)
                        If Not ok Then
                            d.Attributes = keepAttrs
                            d.WrittenBytes = keepW : d.ReadBytes = keepR : d.PercentUsed = keepPu
                            If direct Then
                                d.SmartAvailable = True
                                d.SmartSource = "drive (direct)"
                            End If
                        End If
                    Catch ex As OperationCanceledException
                        Throw
                    Catch ex As Exception
                        d.Attributes = keepAttrs
                        d.WrittenBytes = keepW : d.ReadBytes = keepR : d.PercentUsed = keepPu
                        d.SmartError = ex.Message
                        Log.Write("smartctl failed for disk " & d.Number, ex)
                    End Try
                    If model <> "" Then d.Model = model
                End If
                HealthRules.Evaluate(d)
                Log.Write("Disk " & d.Number & " " & d.Model & ": source " & If(d.SmartSource = "", "Windows", d.SmartSource) & ", health " & d.HealthPercent &
                          ", errors " & d.ErrorCount & ", written " & Fmt.DecimalTb(d.WrittenBytes) & ", attributes " & d.Attributes.Count)
            Next
        End Function

        ''' <summary>Fixed drives with letters.</summary>
        Public Function ReadVolumes(disks As List(Of DiskInfo)) As List(Of VolumeInfo)
            Dim res As New List(Of VolumeInfo)
            Dim sysRoot As String = Path.GetPathRoot(Environment.SystemDirectory).TrimEnd("\"c).ToUpperInvariant()
            For Each di In DriveInfo.GetDrives()
                Try
                    If di.DriveType <> DriveType.Fixed AndAlso di.DriveType <> DriveType.Removable Then Continue For
                    If Not di.IsReady Then Continue For
                    Dim letter = di.Name.TrimEnd("\"c).ToUpperInvariant()
                    Dim v As New VolumeInfo With {.Letter = letter, .Label = di.VolumeLabel, .FileSystem = di.DriveFormat, .SizeBytes = di.TotalSize,
                                                  .FreeBytes = di.TotalFreeSpace, .IsSystem = (letter = sysRoot)}
                    Dim owner = disks.FirstOrDefault(Function(d) d.Volumes.Contains(letter, StringComparer.OrdinalIgnoreCase))
                    If owner IsNot Nothing Then
                        v.DiskNumber = owner.Number
                        v.IsSsd = owner.IsSsd
                    End If
                    res.Add(v)
                Catch
                End Try
            Next
            Return res
        End Function
    End Module
End Namespace
