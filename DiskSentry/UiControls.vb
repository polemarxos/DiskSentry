Imports System.Collections.Generic
Imports System.ComponentModel
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Windows.Forms

Namespace DiskSentry

    ''' <summary>ListView with double buffering (no flicker).</summary>
    Public Class BufferedListView
        Inherits ListView

        ''' <summary>Column that shows the sort arrow in the owner-drawn header (-1 = none).</summary>
        <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
        Public Property SortColumn As Integer = -1
        <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
        Public Property SortAscending As Boolean = True

        Public Sub New()
            DoubleBuffered = True
        End Sub
    End Class

    ''' <summary>Caches icons extracted from program files.</summary>
    Public Module IconCache
        Private ReadOnly _icons As New Dictionary(Of String, Image)(StringComparer.OrdinalIgnoreCase)

        Public Function ForPath(programPath As String) As Image
            If String.IsNullOrEmpty(programPath) Then programPath = "<generic>"
            Dim img As Image = Nothing
            If _icons.TryGetValue(programPath, img) Then Return img
            Try
                Dim expanded = Environment.ExpandEnvironmentVariables(programPath)
                If programPath = "<generic>" Then
                    img = SystemIcons.Shield.ToBitmap()
                ElseIf File.Exists(expanded) Then
                    Using ic = Icon.ExtractAssociatedIcon(expanded)
                        img = ic.ToBitmap()
                    End Using
                End If
            Catch
            End Try
            If img Is Nothing Then img = SystemIcons.Application.ToBitmap()
            _icons(programPath) = img
            Return img
        End Function
    End Module

    ''' <summary>Shared drawing code for the owner-drawn lists.</summary>
    Public Module ListPainter
        Public ReadOnly FontBold As New Font("Segoe UI Semibold", 9.0F)
        Public ReadOnly FontNormal As New Font("Segoe UI", 9.0F)
        Public ReadOnly CellFlags As TextFormatFlags =
            TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix

        Public Sub DrawHeader(e As DrawListViewColumnHeaderEventArgs, sortCol As Integer, sortAsc As Boolean)
            Dim g = e.Graphics
            Using b As New SolidBrush(UiTheme.HeaderBg)
                g.FillRectangle(b, e.Bounds)
            End Using
            Using pen As New Pen(UiTheme.Border)
                g.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1)
            End Using
            Dim txt As String = e.Header.Text
            If e.ColumnIndex = sortCol Then txt &= "  " & If(sortAsc, ChrW(&H25B2), ChrW(&H25BC))
            TextRenderer.DrawText(g, txt, FontBold,
                                  New Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 10), e.Bounds.Height),
                                  UiTheme.TextMuted, CellFlags)
        End Sub

        Public Sub DrawCellBack(g As Graphics, r As Rectangle, selected As Boolean, rowIndex As Integer)
            Dim bg As Color = If(selected, UiTheme.SelectionBg, If(rowIndex Mod 2 = 0, UiTheme.RowBg, UiTheme.RowAlt))
            Using b As New SolidBrush(bg)
                g.FillRectangle(b, r)
            End Using
            Using pen As New Pen(UiTheme.Border)
                g.DrawLine(pen, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1)
            End Using
        End Sub

        Public Sub DrawCellText(g As Graphics, text As String, r As Rectangle, color As Color, Optional bold As Boolean = False, Optional leftPad As Integer = 10)
            TextRenderer.DrawText(g, text, If(bold, FontBold, FontNormal),
                                  New Rectangle(r.X + leftPad, r.Y, Math.Max(1, r.Width - leftPad - 4), r.Height),
                                  color, CellFlags)
        End Sub

        Public Sub DrawBadge(owner As Control, g As Graphics, cell As Rectangle, text As String, back As Color, fore As Color)
            Dim size = TextRenderer.MeasureText(text, FontBold)
            Dim w As Integer = size.Width + UiTheme.Px(owner, 10)
            Dim h As Integer = UiTheme.Px(owner, 24)
            Dim rect As New Rectangle(cell.X + 10, cell.Y + (cell.Height - h) \ 2, w, h)
            g.SmoothingMode = SmoothingMode.AntiAlias
            Using p = UiTheme.RoundedRect(rect, h \ 2), b As New SolidBrush(back)
                g.FillPath(b, p)
            End Using
            g.SmoothingMode = SmoothingMode.Default
            TextRenderer.DrawText(g, text, FontBold, rect, fore,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
        End Sub

        Public Sub DrawDotText(owner As Control, g As Graphics, r As Rectangle, text As String, dotColor As Color, textColor As Color)
            Dim dot As Integer = UiTheme.Px(owner, 8)
            g.SmoothingMode = SmoothingMode.AntiAlias
            Using b As New SolidBrush(dotColor)
                g.FillEllipse(b, r.X + 10, r.Y + (r.Height - dot) \ 2, dot, dot)
            End Using
            g.SmoothingMode = SmoothingMode.Default
            TextRenderer.DrawText(g, text, FontNormal,
                                  New Rectangle(r.X + 10 + dot + 6, r.Y, Math.Max(1, r.Width - dot - 20), r.Height),
                                  textColor, CellFlags)
        End Sub
    End Module

    ''' <summary>A small rounded "status pill" label.</summary>
    Public Class PillLabel
        Inherits Control

        Private _pill As Color = Color.Gray

        <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
        Public Property PillColor As Color
            Get
                Return _pill
            End Get
            Set(value As Color)
                _pill = value
                Invalidate()
            End Set
        End Property

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or
                     ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or
                     ControlStyles.SupportsTransparentBackColor, True)
            BackColor = Color.Transparent
            Font = New Font("Segoe UI Semibold", 9.0F)
            Size = New Size(160, 32)
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias
            Dim r As New Rectangle(0, 0, Width - 1, Height - 1)
            Using path = UiTheme.RoundedRect(r, Height \ 2), b As New SolidBrush(_pill)
                e.Graphics.FillPath(b, path)
            End Using
            TextRenderer.DrawText(e.Graphics, Text, Font, r, Color.White,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
        End Sub
    End Class

    ''' <summary>Tab strip used to switch between the Rules / Connections / Data usage pages.</summary>
    Public Class NavBar
        Inherits Control

        Private ReadOnly _items As New List(Of String)
        Private ReadOnly _rects As New List(Of Rectangle)
        Private _selected As Integer = 0
        Private ReadOnly _font As New Font("Segoe UI Semibold", 10.0F)

        Public Event SelectedChanged As EventHandler

        <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
        Public Property SelectedIndex As Integer
            Get
                Return _selected
            End Get
            Set(value As Integer)
                If value = _selected Then Return
                _selected = value
                Invalidate()
                RaiseEvent SelectedChanged(Me, EventArgs.Empty)
            End Set
        End Property

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or
                     ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            Height = Ui.Dpx(44)
            Dock = DockStyle.Top
        End Sub

        Public Sub SetItems(ParamArray names As String())
            _items.Clear()
            _items.AddRange(names)
            Invalidate()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g = e.Graphics
            g.Clear(UiTheme.CardBg)
            _rects.Clear()
            Dim x As Integer = UiTheme.Px(Me, 14)
            For i As Integer = 0 To _items.Count - 1
                Dim sz = TextRenderer.MeasureText(_items(i), _font)
                Dim w As Integer = sz.Width + UiTheme.Px(Me, 24)
                Dim r As New Rectangle(x, 0, w, Height)
                _rects.Add(r)
                Dim sel As Boolean = (i = _selected)
                TextRenderer.DrawText(g, _items(i), _font, r, If(sel, UiTheme.Accent, UiTheme.TextMuted),
                                      TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
                If sel Then
                    Using b As New SolidBrush(UiTheme.Accent)
                        g.FillRectangle(b, r.X + 8, Height - 3, r.Width - 16, 3)
                    End Using
                End If
                x += w
            Next
            Using pen As New Pen(UiTheme.Border)
                g.DrawLine(pen, 0, Height - 1, Width, Height - 1)
            End Using
        End Sub

        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            MyBase.OnMouseDown(e)
            For i As Integer = 0 To _rects.Count - 1
                If _rects(i).Contains(e.Location) Then
                    SelectedIndex = i
                    Exit For
                End If
            Next
        End Sub

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            MyBase.OnMouseMove(e)
            Dim hand As Boolean = False
            For Each r In _rects
                If r.Contains(e.Location) Then hand = True
            Next
            Cursor = If(hand, Cursors.Hand, Cursors.Default)
        End Sub
    End Class


End Namespace
