Option Strict On

Imports System.IO
Imports System.Runtime.InteropServices
Imports Microsoft.Win32.SafeHandles

Namespace DiskSentry

    ''' <summary>
    ''' Reads health data straight from the drives (no smartctl needed): the NVMe health log through
    ''' IOCTL_STORAGE_QUERY_PROPERTY, and ATA SMART data/thresholds through ATA pass-through or the older SMART_RCV_DRIVE_DATA.
    ''' Only reads. Same method as Nipsis.
    ''' </summary>
    Public Module DirectSmart

        <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
        Private Function CreateFile(name As String, access As UInteger, share As UInteger, sec As IntPtr, disposition As UInteger, flags As UInteger, template As IntPtr) As SafeFileHandle
        End Function

        <DllImport("kernel32.dll", SetLastError:=True)>
        Private Function DeviceIoControl(h As SafeFileHandle, code As UInteger, inBuf As Byte(), inSize As Integer, outBuf As Byte(), outSize As Integer, ByRef returned As Integer, overlapped As IntPtr) As Boolean
        End Function

        Private Const GENERIC_READ As UInteger = &H80000000UI
        Private Const GENERIC_WRITE As UInteger = &H40000000UI
        Private Const OPEN_EXISTING As UInteger = 3
        Private Const IOCTL_STORAGE_QUERY_PROPERTY As UInteger = &H2D1400UI
        Private Const IOCTL_ATA_PASS_THROUGH As UInteger = &H4D02CUI
        Private Const SMART_RCV_DRIVE_DATA As UInteger = &H7C088UI

        Private Function OpenDisk(n As Integer) As SafeFileHandle
            Dim h = CreateFile("\\.\PhysicalDrive" & n, GENERIC_READ Or GENERIC_WRITE, 3, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero)
            If h.IsInvalid Then Throw New IOException("Cannot open disk " & n & " (error " & Marshal.GetLastWin32Error() & ")")
            Return h
        End Function

        ''' <summary>Reads what the drive reports into d. Returns True when data was read.</summary>
        Public Function Read(d As DiskInfo) As Boolean
            Try
                If d.Bus = "NVMe" Then
                    Dim log = ReadNvmeLog(d.Number)
                    If log Is Nothing Then Return False
                    NativeSmart.ApplyNvmeLog(d, log)
                    Return True
                End If
                If d.Bus = "SATA" OrElse d.Bus = "ATA" OrElse d.Bus = "RAID" OrElse d.Bus = "" Then
                    Dim data = ReadAta(d.Number, &HD0)
                    Dim viaLegacy As Boolean = False
                    If data Is Nothing Then
                        data = ReadLegacy(d.Number, &HD0)
                        viaLegacy = True
                    End If
                    If data Is Nothing Then Return False
                    Dim thr = If(viaLegacy, ReadLegacy(d.Number, &HD1), ReadAta(d.Number, &HD1))
                    Dim attrs = NativeSmart.ParseAta(data, thr)
                    If attrs.Count = 0 Then Return False
                    NativeSmart.ApplyAta(d, attrs)
                    Return True
                End If
            Catch ex As Exception
                Log.Write("Direct SMART read failed for disk " & d.Number & ": " & ex.Message)
            End Try
            Return False
        End Function

        ''' <summary>NVMe SMART / Health log (log page 02h).</summary>
        Private Function ReadNvmeLog(n As Integer) As Byte()
            Const headerSize As Integer = 8 + 40
            Dim buf(headerSize + 512 - 1) As Byte
            BitConverter.GetBytes(50).CopyTo(buf, 0)      ' StorageDeviceProtocolSpecificProperty
            BitConverter.GetBytes(0).CopyTo(buf, 4)       ' PropertyStandardQuery
            BitConverter.GetBytes(3).CopyTo(buf, 8)       ' ProtocolTypeNvme
            BitConverter.GetBytes(2).CopyTo(buf, 12)      ' NVMeDataTypeLogPage
            BitConverter.GetBytes(2).CopyTo(buf, 16)      ' NVME_LOG_PAGE_HEALTH_INFO
            BitConverter.GetBytes(0).CopyTo(buf, 20)
            BitConverter.GetBytes(40).CopyTo(buf, 24)     ' ProtocolDataOffset
            BitConverter.GetBytes(512).CopyTo(buf, 28)    ' ProtocolDataLength
            Using h = OpenDisk(n)
                Dim got As Integer
                If Not DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, buf, buf.Length, buf, buf.Length, got, IntPtr.Zero) Then
                    ' some drivers want the whole-controller id
                    BitConverter.GetBytes(&HFFFFFFFF).CopyTo(buf, 20)
                    If Not DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, buf, buf.Length, buf, buf.Length, got, IntPtr.Zero) Then Return Nothing
                End If
            End Using
            ' answer: STORAGE_PROTOCOL_DATA_DESCRIPTOR (Version, Size) + STORAGE_PROTOCOL_SPECIFIC_DATA + the log
            Dim offset As Integer = 8 + BitConverter.ToInt32(buf, 8 + 16)
            Dim length As Integer = BitConverter.ToInt32(buf, 8 + 20)
            If offset < 8 OrElse length < 512 OrElse offset + 512 > buf.Length Then Return Nothing
            Return buf.AsSpan(offset, 512).ToArray()
        End Function

        ''' <summary>ATA SMART READ DATA (D0) or READ THRESHOLDS (D1) through IOCTL_ATA_PASS_THROUGH (64-bit ATA_PASS_THROUGH_EX).</summary>
        Private Function ReadAta(n As Integer, feature As Byte) As Byte()
            Const headerSize As Integer = 48
            Dim buf(headerSize + 512 - 1) As Byte
            BitConverter.GetBytes(CUShort(headerSize)).CopyTo(buf, 0)   ' Length
            BitConverter.GetBytes(CUShort(&H3)).CopyTo(buf, 2)          ' ATA_FLAGS_DRDY_REQUIRED | ATA_FLAGS_DATA_IN
            BitConverter.GetBytes(512).CopyTo(buf, 8)                   ' DataTransferLength
            BitConverter.GetBytes(10).CopyTo(buf, 12)                   ' TimeOutValue (s)
            BitConverter.GetBytes(CLng(headerSize)).CopyTo(buf, 24)     ' DataBufferOffset
            Dim tf As Byte() = {feature, 1, 1, &H4F, &HC2, &HA0, &HB0, 0}   ' SMART command, signature 4F/C2
            tf.CopyTo(buf, 40)
            Using h = OpenDisk(n)
                Dim got As Integer
                If Not DeviceIoControl(h, IOCTL_ATA_PASS_THROUGH, buf, buf.Length, buf, buf.Length, got, IntPtr.Zero) Then Return Nothing
                If got < headerSize + 362 Then Return Nothing
            End Using
            Dim data = buf.AsSpan(headerSize, 512).ToArray()
            Return If(IsEmpty(data), Nothing, data)
        End Function

        ''' <summary>The older SMART_RCV_DRIVE_DATA call, which some controllers answer when they refuse pass-through.</summary>
        Private Function ReadLegacy(n As Integer, feature As Byte) As Byte()
            Dim input(32) As Byte
            BitConverter.GetBytes(512).CopyTo(input, 0)
            Dim regs As Byte() = {feature, 1, 1, &H4F, &HC2, CByte(&HA0 Or ((n And 1) << 4)), &HB0, 0}
            regs.CopyTo(input, 4)
            input(12) = CByte(n And &HFF)
            Dim output(16 + 512 - 1) As Byte
            Using h = OpenDisk(n)
                Dim got As Integer
                If Not DeviceIoControl(h, SMART_RCV_DRIVE_DATA, input, input.Length, output, output.Length, got, IntPtr.Zero) Then Return Nothing
                If got < 16 + 362 Then Return Nothing
            End Using
            Dim data = output.AsSpan(16, 512).ToArray()
            Return If(IsEmpty(data), Nothing, data)
        End Function

        Private Function IsEmpty(b As Byte()) As Boolean
            For i As Integer = 2 To 361
                If b(i) <> 0 Then Return False
            Next
            Return True
        End Function
    End Module
End Namespace
