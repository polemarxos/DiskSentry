Option Strict On

Imports System.Text.RegularExpressions

Namespace DiskSentry

    ''' <summary>Small, testable parts of the self-update: version numbers and checksum files.</summary>
    Public Module UpdateLogic

        Private ReadOnly VersionPart As New Regex("(\d+)\.(\d+)(?:\.(\d+))?", RegexOptions.Compiled)

        ''' <summary>"v1.2.3", "1.2.3", "DiskSentry 1.2" -> Version (missing parts are 0). Nothing when there is no version.</summary>
        Public Function ParseVersion(text As String) As Version
            If String.IsNullOrWhiteSpace(text) Then Return Nothing
            Dim m = VersionPart.Match(text)
            If Not m.Success Then Return Nothing
            Dim build As Integer = If(m.Groups(3).Success, Integer.Parse(m.Groups(3).Value), 0)
            Return New Version(Integer.Parse(m.Groups(1).Value), Integer.Parse(m.Groups(2).Value), build)
        End Function

        ''' <summary>Compares major.minor.build numerically, so 1.10.0 is newer than 1.9.9.</summary>
        Public Function IsNewer(latest As Version, current As Version) As Boolean
            If latest Is Nothing Then Return False
            If current Is Nothing Then Return True
            Dim a As New Version(latest.Major, latest.Minor, Math.Max(0, latest.Build))
            Dim b As New Version(current.Major, current.Minor, Math.Max(0, current.Build))
            Return a > b
        End Function

        ''' <summary>The SHA-256 for fileName in a SHA256SUMS.txt ("hash  name" lines), lower case, or "" when missing.</summary>
        Public Function HashFromSums(sumsText As String, fileName As String) As String
            If String.IsNullOrEmpty(sumsText) OrElse String.IsNullOrEmpty(fileName) Then Return ""
            For Each raw In sumsText.Split({vbLf}, StringSplitOptions.RemoveEmptyEntries)
                Dim line As String = raw.Trim()
                Dim m = Regex.Match(line, "^([0-9a-fA-F]{64})\s+\*?(.+)$")
                If m.Success AndAlso m.Groups(2).Value.Trim().Equals(fileName, StringComparison.OrdinalIgnoreCase) Then
                    Return m.Groups(1).Value.ToLowerInvariant()
                End If
            Next
            Return ""
        End Function
    End Module
End Namespace
