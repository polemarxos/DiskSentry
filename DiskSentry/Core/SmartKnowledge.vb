Option Strict On

Imports System.Collections.Generic

Namespace DiskSentry

    ''' <summary>Plain-language meanings of the common SMART attributes, and which ones point to a dying disk.</summary>
    Public Module SmartKnowledge

        Private ReadOnly _ata As New Dictionary(Of Integer, String) From {
            {1, "Read errors the disk had to correct. Only meaningful on some makes (Seagate shows huge raw numbers that are normal)."},
            {3, "Time the platters need to spin up. Rising values point to a worn motor."},
            {4, "How many times the disk started spinning."},
            {5, "Bad sectors the disk replaced with spare ones. Any rise means the surface or flash is wearing out - back up and watch it."},
            {7, "Head positioning errors. Only meaningful on some makes (raw numbers can be huge and normal)."},
            {9, "Hours the disk has been powered on."},
            {10, "Spin-up retries. Above 0 means the motor or power supply has trouble."},
            {12, "How many times the disk was powered on."},
            {170, "Spare flash blocks still free for replacing worn ones (SSD)."},
            {171, "Program (write) failures of the flash (SSD)."},
            {172, "Erase failures of the flash (SSD)."},
            {173, "Average erase count of the flash cells - wear (SSD)."},
            {174, "Power losses without a proper shutdown (SSD)."},
            {177, "Wear leveling count: the normalized value is the life left in % (Samsung SSDs)."},
            {179, "Reserved blocks used (SSD)."},
            {181, "Program failures (SSD)."},
            {182, "Erase failures (SSD)."},
            {183, "Times the link fell back to a slower SATA speed. Often a cable or port problem."},
            {184, "End-to-end errors: data was damaged inside the disk's own memory. Above 0 is a hardware fault."},
            {187, "Errors the disk could not correct. Above 0 means data was lost - back up now."},
            {188, "Commands that timed out. Often power or cable problems."},
            {190, "Air flow temperature."},
            {194, "Temperature."},
            {195, "Errors corrected by the disk's error correction (ECC)."},
            {196, "Reallocation events (how often sectors were swapped for spares)."},
            {197, "Unstable sectors waiting to be checked. Above 0 means sectors may be unreadable - back up and run a surface scan."},
            {198, "Sectors that could not be read or written at all in an offline scan. Above 0 means damaged surface/flash."},
            {199, "Data transfer errors between disk and PC. Almost always a bad SATA cable or loose connector, not the disk."},
            {200, "Write errors (HDD)."},
            {202, "Percent of rated life used (Crucial/Micron SSDs). The normalized value is the life left."},
            {231, "Life left of the SSD in %."},
            {232, "Spare space left for replacing worn flash (SSD)."},
            {233, "Media wear indicator (Intel and others): the normalized value counts down from 100 as the flash wears."},
            {234, "Total data read or written in vendor units."},
            {235, "Power-loss protection / good blocks (vendor specific)."},
            {241, "Total data written by the PC over the disk's life. This is what wears an SSD."},
            {242, "Total data read by the PC over the disk's life."},
            {246, "Total data written (vendor units, Crucial/Micron)."},
            {248, "Life left in % (some SSDs)."}
        }

        ''' <summary>Attributes where any raw count above 0 is a warning sign.</summary>
        Public ReadOnly Property BadIfRawAboveZero As Integer() = {5, 10, 184, 187, 196, 197, 198}

        Public Function Meaning(id As Integer, name As String) As String
            Dim m As String = Nothing
            If _ata.TryGetValue(id, m) Then Return m
            Dim n As String = If(name, "").Replace("_", " ")
            Return If(n = "", "Vendor-specific value.", "Vendor-specific: " & n & ".")
        End Function

        ''' <summary>Meanings of the NVMe health log fields.</summary>
        Public Function NvmeMeaning(field As String) As String
            Select Case field
                Case "Critical Warning" : Return "0 is good. Anything else means the SSD reports a serious problem (spare space low, overheating, read-only, or a backup-power fault)."
                Case "Temperature" : Return "Current temperature. NVMe SSDs slow down to protect themselves around 70-80 °C."
                Case "Available Spare" : Return "Spare flash left for replacing worn blocks. It should stay above the threshold."
                Case "Available Spare Threshold" : Return "When the spare falls below this, the SSD warns that it is near the end."
                Case "Percentage Used" : Return "Rated life used. 100 % means the rated endurance is reached (the SSD usually keeps working for a while, but plan a replacement)."
                Case "Data Units Written" : Return "Total data written by the PC over the SSD's life. This is what wears the flash."
                Case "Data Units Read" : Return "Total data read over the SSD's life (reading doesn't wear an SSD)."
                Case "Power Cycles" : Return "How many times it was powered on."
                Case "Power On Hours" : Return "Hours it has been powered on."
                Case "Unsafe Shutdowns" : Return "Power cuts or forced shutdowns. Many of them can damage data that was being written."
                Case "Media and Data Integrity Errors" : Return "Errors the SSD could not correct. Above 0 means data was lost - back up now."
                Case "Error Information Log Entries" : Return "Errors logged by the controller. Often harmless (rejected commands); worry only together with media errors."
                Case "Warning Comp. Temperature Time" : Return "Minutes spent above the warning temperature."
                Case "Critical Comp. Temperature Time" : Return "Minutes spent above the critical temperature."
                Case Else : Return ""
            End Select
        End Function
    End Module
End Namespace
