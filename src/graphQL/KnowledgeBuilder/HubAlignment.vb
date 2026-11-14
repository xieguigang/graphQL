#Region "Microsoft.VisualBasic::66b806c5f5c5879e969dc5d7c3785cd3, src\graphQL\KnowledgeBuilder\HubAlignment.vb"

    ' Author:
    ' 
    '       asuka (amethyst.asuka@gcmodeller.org)
    '       xie (genetics@smrucc.org)
    '       xieguigang (xie.guigang@live.com)
    ' 
    ' Copyright (c) 2018 GPL3 Licensed
    ' 
    ' 
    ' GNU GENERAL PUBLIC LICENSE (GPL3)
    ' 
    ' 
    ' This program is free software: you can redistribute it and/or modify
    ' it under the terms of the GNU General Public License as published by
    ' the Free Software Foundation, either version 3 of the License, or
    ' (at your option) any later version.
    ' 
    ' This program is distributed in the hope that it will be useful,
    ' but WITHOUT ANY WARRANTY; without even the implied warranty of
    ' MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    ' GNU General Public License for more details.
    ' 
    ' You should have received a copy of the GNU General Public License
    ' along with this program. If not, see <http://www.gnu.org/licenses/>.



    ' /********************************************************************************/

    ' Summaries:


    ' Code Statistics:

    '   Total Lines: 20
    '    Code Lines: 14
    ' Comment Lines: 0
    '   Blank Lines: 6
    '     File Size: 635 B


    ' Class HubAlignment
    ' 
    '     Constructor: (+1 Overloads) Sub New
    '     Function: GetObject, GetSimilarity
    ' 
    ' /********************************************************************************/

#End Region

Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports Microsoft.VisualBasic.Data.GraphTheory.Analysis.Similarity
Imports Microsoft.VisualBasic.DataMining.BinaryTree

Public Class HubAlignment : Inherits ComparisonProvider

    ReadOnly matrix As Dictionary(Of String, Dictionary(Of String, Double))

    ''' <summary>
    ''' The share matrix now holds normalized [0, 1] similarities rather than
    ''' raw shared-neighbour counts, so the BTreeCluster thresholds are on a
    ''' stable scale across graphs of different sizes.
    ''' </summary>
    Public Sub New(matrix As Dictionary(Of String, Dictionary(Of String, Double)),
                   equals As Double, gt As Double)
        MyBase.New(equals, gt)

        Me.matrix = If(matrix, New Dictionary(Of String, Dictionary(Of String, Double))())
        Call ClampMatrix(Me.matrix)
    End Sub

    ''' <summary>Defensively clamp every matrix cell into [0, 1].</summary>
    Public Shared Sub ClampMatrix(matrix As Dictionary(Of String, Dictionary(Of String, Double)))
        If matrix Is Nothing Then Return

        For Each row As Dictionary(Of String, Double) In matrix.Values
            If row Is Nothing Then Continue For

            Dim keys As New List(Of String)(row.Keys)
            For Each key As String In keys
                row(key) = SetSimilarity.Clamp01(row(key))
            Next
        Next
    End Sub

    Public Overrides Function GetSimilarity(x As String, y As String) As Double
        Dim row As Dictionary(Of String, Double) = Nothing

        If Not matrix.TryGetValue(x, row) OrElse row Is Nothing Then Return 0.0

        Dim value As Double = 0.0
        If row.TryGetValue(y, value) Then Return SetSimilarity.Clamp01(value)
        Return 0.0
    End Function

    Public Overrides Function GetObject(id As String) As Object
        Dim row As Dictionary(Of String, Double) = Nothing
        If matrix.TryGetValue(id, row) Then Return row
        Return Nothing
    End Function

End Class
