Option Strict Off

Imports System.Drawing
Imports System.Windows.Forms

Namespace DiskSentry

    ''' <summary>Small factory helpers so every page builds its controls the same way (and the theme can restyle them).</summary>
    Public Module Ui

        ''' <summary>Display scale (1 at 100 %, 1.5 at 150 %). Sizes in this app are written for 100 % and pass through Dpx().</summary>
        Public ReadOnly Factor As Single = ReadFactor()

        Private Function ReadFactor() As Single
            Try
                Using g = Graphics.FromHwnd(IntPtr.Zero)
                    Return Math.Max(1.0F, g.DpiX / 96.0F)
                End Using
            Catch
                Return 1.0F
            End Try
        End Function

        Public Function Dpx(n As Integer) As Integer
            Return CInt(Math.Round(n * Factor))
        End Function

        Public Function DpxPad(l As Integer, t As Integer, r As Integer, b As Integer) As Padding
            Return New Padding(Dpx(l), Dpx(t), Dpx(r), Dpx(b))
        End Function

        Public Function DpxSize(w As Integer, h As Integer) As Size
            Return New Size(Dpx(w), Dpx(h))
        End Function

        Public ReadOnly FontTitle As New Font("Segoe UI Semibold", 15.0F)
        Public ReadOnly FontSection As New Font("Segoe UI Semibold", 10.5F)
        Public ReadOnly FontBody As New Font("Segoe UI", 9.75F)
        Public ReadOnly FontBold As New Font("Segoe UI Semibold", 9.75F)
        Public ReadOnly FontSmall As New Font("Segoe UI", 8.75F)
        Public ReadOnly FontMono As New Font("Consolas", 9.0F)

        Public Function Btn(text As String, kind As ButtonKind, Optional width As Integer = 0) As Button
            Dim b As New Button With {.Text = text, .Tag = kind, .AutoSize = False, .Height = Ui.Dpx(32), .Margin = Ui.DpxPad(0, 0, 8, 0)}
            UiTheme.StyleButton(b, kind)
            b.Height = Ui.Dpx(32)
            b.Width = If(width > 0, Dpx(width), TextRenderer.MeasureText(text, b.Font).Width + Dpx(30))
            Return b
        End Function

        Public Function Lbl(text As String, Optional font As Font = Nothing, Optional role As String = Nothing) As Label
            Return New Label With {.Text = text, .AutoSize = True, .Font = If(font, FontBody), .Tag = role,
                                   .Margin = Ui.DpxPad(0, 0, 0, 6), .UseMnemonic = False}
        End Function

        ''' <summary>A label that wraps at the given width (updated by the page when it resizes).</summary>
        Public Function Para(text As String, width As Integer, Optional font As Font = Nothing, Optional role As String = Nothing) As Label
            Dim l = Lbl(text, font, role)
            l.MaximumSize = New Size(Math.Max(100, width), 0)
            Return l
        End Function

        ''' <summary>A themed ListView in details mode with an owner-drawn header (so it follows the dark theme).</summary>
        Public Function List(ParamArray columns As String()) As BufferedListView
            Dim lv As New BufferedListView With {.View = View.Details, .FullRowSelect = True, .HideSelection = False, .MultiSelect = False,
                                                 .BorderStyle = BorderStyle.None, .Font = FontBody, .OwnerDraw = True, .Dock = DockStyle.Fill}
            For Each c In columns
                Dim parts = c.Split("|"c)
                Dim w As Integer = Dpx(If(parts.Length > 1, Integer.Parse(parts(1)), 120))
                lv.Columns.Add(parts(0), w)
            Next
            AddHandler lv.DrawColumnHeader, Sub(s, e) ListPainter.DrawHeader(e, lv.SortColumn, lv.SortAscending)
            ' rows are drawn here too, so selection and text colors follow the theme (the default drawing uses black
            ' text on the selection when the list doesn't have the focus, which is unreadable in the dark theme)
            AddHandler lv.DrawItem, Sub(s, e) e.DrawDefault = False
            ' the last column fills the rest of the width, so no unpainted header area is left on the right
            AddHandler lv.Resize, Sub() FillLastColumn(lv)
            AddHandler lv.HandleCreated, Sub() FillLastColumn(lv)
            AddHandler lv.DrawSubItem, AddressOf DrawRow
            Return lv
        End Function

        Private Sub FillLastColumn(lv As ListView)
            If lv.Columns.Count = 0 OrElse Not lv.IsHandleCreated Then Return
            Dim used As Integer = 0
            For i As Integer = 0 To lv.Columns.Count - 2
                used += lv.Columns(i).Width
            Next
            Dim last = lv.Columns(lv.Columns.Count - 1)
            If last.Tag Is Nothing Then last.Tag = last.Width          ' the designed width is the minimum
            Dim want As Integer = Math.Max(CInt(last.Tag), lv.ClientSize.Width - used - 1)
            If last.Width <> want Then last.Width = want
        End Sub

        Private Sub DrawRow(sender As Object, e As DrawListViewSubItemEventArgs)
            Dim lv = DirectCast(sender, ListView)
            If e.Item Is Nothing OrElse e.SubItem Is Nothing Then
                e.DrawDefault = True
                Return
            End If
            Dim g = e.Graphics
            Dim r As Rectangle = e.Bounds
            ListPainter.DrawCellBack(g, r, e.Item.Selected, e.ItemIndex)
            Dim pad As Integer = Dpx(6)
            If e.ColumnIndex = 0 AndAlso lv.CheckBoxes Then
                Dim box As Integer = Dpx(13)
                Dim pt As New Point(r.X + Dpx(4), r.Y + (r.Height - box) \ 2)
                CheckBoxRenderer.DrawCheckBox(g, pt, If(e.Item.Checked, VisualStyles.CheckBoxState.CheckedNormal, VisualStyles.CheckBoxState.UncheckedNormal))
                pad = Dpx(4) + box + Dpx(6)
            End If
            Dim useItem As Boolean = e.Item.UseItemStyleForSubItems OrElse e.ColumnIndex = 0
            Dim color As Color = If(useItem, e.Item.ForeColor, e.SubItem.ForeColor)
            If color.IsEmpty OrElse color = SystemColors.WindowText OrElse color = SystemColors.ControlText OrElse color = lv.ForeColor Then color = UiTheme.TextPrimary
            Dim font As Font = If(useItem, e.Item.Font, e.SubItem.Font)
            If font Is Nothing Then font = lv.Font
            TextRenderer.DrawText(g, e.SubItem.Text, font, New Rectangle(r.X + pad, r.Y, Math.Max(1, r.Width - pad - Dpx(4)), r.Height), color, ListPainter.CellFlags)
        End Sub

        Public Function Toolbar() As FlowLayoutPanel
            Return New FlowLayoutPanel With {.Dock = DockStyle.Top, .Height = Ui.Dpx(52), .Padding = Ui.DpxPad(14, 10, 14, 8),
                                             .WrapContents = False, .AutoScroll = False, .Tag = "card"}
        End Function

        ''' <summary>A vertical, scrolling stack of controls (the detail panes).</summary>
        Public Function Stack() As FlowLayoutPanel
            Dim p As New FlowLayoutPanel With {.Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown, .WrapContents = False,
                                               .AutoScroll = True, .Padding = Ui.DpxPad(18, 14, 18, 18), .Tag = "card"}
            ' a scrolling FlowLayoutPanel ignores its bottom padding, so the last line could not be scrolled into view:
            ' keep an empty spacer as the last control
            AddHandler p.ControlAdded, Sub(s, e)
                                           If e.Control.Name = "endgap" Then Return
                                           Dim gap As Control = Nothing
                                           For Each c As Control In p.Controls
                                               If c.Name = "endgap" Then gap = c
                                           Next
                                           If gap Is Nothing Then
                                               gap = New Panel With {.Name = "endgap", .Height = Ui.Dpx(36), .Width = Ui.Dpx(10), .Margin = Padding.Empty, .Tag = "card"}
                                               p.Controls.Add(gap)
                                           Else
                                               p.Controls.SetChildIndex(gap, p.Controls.Count - 1)
                                           End If
                                       End Sub
            Return p
        End Function

        ''' <summary>A side-by-side split whose divider follows the theme.</summary>
        Public Function Split() As SplitContainer
            Return New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Vertical, .SplitterWidth = 5, .BackColor = UiTheme.Border}
        End Function

        ''' <summary>Removes and disposes everything in a panel (the detail panes are rebuilt on every selection).</summary>
        Public Sub ClearPanel(p As Control)
            Dim old As New System.Collections.Generic.List(Of Control)
            For Each c As Control In p.Controls
                old.Add(c)
            Next
            p.Controls.Clear()
            For Each c In old
                c.Dispose()
            Next
        End Sub

        Public Function Gap(h As Integer) As Control
            Return New Panel With {.Height = h, .Width = Ui.Dpx(10), .Margin = Padding.Empty, .Tag = "card"}
        End Function

        Public Function LevelColor(l As HealthLevel) As Color
            Select Case l
                Case HealthLevel.Good : Return UiTheme.Green
                Case HealthLevel.Caution : Return UiTheme.Warn
                Case HealthLevel.Bad : Return UiTheme.Red
                Case Else : Return Color.FromArgb(107, 114, 128)
            End Select
        End Function

        Public Function ImpactColor(i As Impact) As Color
            Select Case i
                Case Impact.High : Return UiTheme.Red
                Case Impact.Medium : Return UiTheme.Warn
                Case Else : Return Color.FromArgb(107, 114, 128)
            End Select
        End Function

        ''' <summary>Makes wrapping labels and lists in a scrolling stack follow its width.</summary>
        Public Sub FitStack(stack As Control)
            Dim w As Integer = Math.Max(200, stack.ClientSize.Width - stack.Padding.Horizontal - Dpx(24))
            For Each c As Control In stack.Controls
                If TypeOf c Is Label AndAlso c.MaximumSize.Width > 0 Then
                    c.MaximumSize = New Size(w, 0)
                ElseIf TypeOf c Is ListView OrElse TypeOf c Is TableLayoutPanel OrElse (TypeOf c.Tag Is String AndAlso CStr(c.Tag) = "wide") Then
                    c.Width = w
                End If
            Next
        End Sub

        Public Function Pill(text As String, color As Color) As PillLabel
            Dim p As New PillLabel With {.Text = text, .PillColor = color, .Tag = "keep", .Margin = Ui.DpxPad(0, 2, 0, 10)}
            Dim w As Integer = TextRenderer.MeasureText(text, p.Font).Width + Dpx(28)
            p.Size = New Size(w, Ui.Dpx(26))
            Return p
        End Function

        Public Sub Status(owner As Control, text As String)
            Dim f = TryCast(owner.FindForm(), MainForm)
            If f IsNot Nothing Then f.SetStatus(text)
        End Sub
    End Module
End Namespace
