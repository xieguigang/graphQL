#Region "Microsoft.VisualBasic::8b2a18e66e11876b67750785e5ddd8eb, src\graphQL\KnowledgeBuilder\KnowledgeAlignment.vb"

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

    '   Total Lines: 88
    '    Code Lines: 64
    ' Comment Lines: 9
    '   Blank Lines: 15
    '     File Size: 2.62 KB


    ' Class KnowledgeAlignment
    ' 
    '     Properties: AllUniqueTerms
    ' 
    '     Constructor: (+1 Overloads) Sub New
    ' 
    '     Function: GetMembers, GetObject, GetSimilarity
    ' 
    '     Sub: getScoreXy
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

Public Class KnowledgeAlignment : Inherits ComparisonProvider

    ReadOnly all As New Dictionary(Of String, KnowledgeFrameRow)()
    ReadOnly fieldSet As String()
    ReadOnly fieldWeights As Dictionary(Of String, Double)
    ReadOnly termIds As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
    ReadOnly idf As IdfIndex

    Public ReadOnly Property AllUniqueTerms As IEnumerable(Of String)
        Get
            Return all.Keys
        End Get
    End Property

    ''' <summary>
    ''' Build an alignment provider over knowledge frame rows.
    ''' </summary>
    ''' <param name="all">The rows to cluster.</param>
    ''' <param name="fieldSet">Data fields used to produce the alignment score.</param>
    ''' <param name="equals">Score level for constructing a binary tree cluster.</param>
    ''' <param name="gt">Score level for creating a binary tree branch.</param>
    ''' <param name="weights">Optional per-field importance weights.</param>
    ''' <remarks>
    ''' The old implementation built two asymmetric vectors (x=1, y=jaccard)
    ''' and compared them with SSM, which was neither symmetric nor a meaningful
    ''' similarity. It also treated empty fields as a perfect mismatch signal
    ''' and gave every field the same weight. Now each field contributes a
    ''' weighted Jaccard over IDF-rarity-weighted terms, and the field scores
    ''' are averaged with configurable weights.
    ''' </remarks>
    Public Sub New(all As IEnumerable(Of KnowledgeFrameRow), fieldSet As String(),
                   equals As Double, gt As Double,
                   Optional weights As Dictionary(Of String, Double) = Nothing)
        MyBase.New(equals, gt)

        Me.fieldSet = If(fieldSet, New String() {})
        Me.fieldWeights = weights

        For Each row As KnowledgeFrameRow In all
            If row Is Nothing OrElse row.UniqeId Is Nothing Then Continue For
            Me.all(row.UniqeId) = row
        Next

        Dim rows As New List(Of IEnumerable(Of Integer))()

        For Each row As KnowledgeFrameRow In Me.all.Values
            Dim ids As New HashSet(Of Integer)()

            For Each field As String In Me.fieldSet
                Dim values As String() = row(field)
                If values Is Nothing Then Continue For

                For Each value As String In values
                    If String.IsNullOrEmpty(value) Then Continue For
                    ids.Add(RegisterTerm(field, value))
                Next
            Next

            rows.Add(ids)
        Next

        idf = New IdfIndex(rows)
    End Sub

    Private Function RegisterTerm(field As String, value As String) As Integer
        Dim key As String = field & ":" & value.ToLowerInvariant()
        Dim id As Integer = -1

        If termIds.TryGetValue(key, id) Then Return id

        id = termIds.Count
        termIds(key) = id
        Return id
    End Function

    Private Function FieldWeight(field As String) As Double
        Dim weight As Double = 1.0

        If fieldWeights IsNot Nothing AndAlso fieldWeights.TryGetValue(field, weight) AndAlso weight > 0.0 Then
            Return weight
        End If
        Return 1.0
    End Function

    Public Function GetMembers(ref As BTreeCluster) As KnowledgeFrameRow()
        Dim result As New List(Of KnowledgeFrameRow)()

        If ref Is Nothing OrElse ref.members Is Nothing Then Return result.ToArray()

        For Each id As String In ref.members
            Dim row As KnowledgeFrameRow = Nothing
            If all.TryGetValue(id, row) Then result.Add(row)
        Next

        Return result.ToArray()
    End Function

    Public Overrides Function GetSimilarity(x As String, y As String) As Double
        Dim a As KnowledgeFrameRow = Nothing
        Dim b As KnowledgeFrameRow = Nothing

        If Not all.TryGetValue(x, a) OrElse Not all.TryGetValue(y, b) Then Return 0.0
        If fieldSet.Length = 0 Then Return 0.0

        Dim total As Double = 0.0
        Dim weightSum As Double = 0.0

        For Each field As String In fieldSet
            Dim wa As Dictionary(Of Integer, Double) = Nothing
            Dim wb As Dictionary(Of Integer, Double) = Nothing

            Call getScoreXy(a, b, field, wa, wb)

            Dim weight As Double = FieldWeight(field)
            total += weight * SetSimilarity.WeightedJaccard(wa, wb)
            weightSum += weight
        Next

        If weightSum <= 0.0 Then Return 0.0
        Return SetSimilarity.Clamp01(total / weightSum)
    End Function

    ''' <summary>
    ''' Symmetric construction: both sides get an IDF-weighted term vector for
    ''' one field. Neither input row is mutated.
    ''' </summary>
    Private Sub getScoreXy(a As KnowledgeFrameRow, b As KnowledgeFrameRow, ref As String,
                           ByRef x As Dictionary(Of Integer, Double),
                           ByRef y As Dictionary(Of Integer, Double))
        Dim weight As Double = FieldWeight(ref)

        x = BuildWeights(a, ref, weight)
        y = BuildWeights(b, ref, weight)
    End Sub

    Private Function BuildWeights(row As KnowledgeFrameRow, ref As String,
                                  weight As Double) As Dictionary(Of Integer, Double)
        Dim result As New Dictionary(Of Integer, Double)()
        Dim values As String() = row(ref)

        If values Is Nothing Then Return result

        For Each value As String In values
            If String.IsNullOrEmpty(value) Then Continue For

            Dim key As String = ref & ":" & value.ToLowerInvariant()
            Dim id As Integer = -1

            If Not termIds.TryGetValue(key, id) Then Continue For
            result(id) = idf.Idf(id) * weight
        Next

        Return result
    End Function

    Public Overrides Function GetObject(id As String) As Object
        Dim row As KnowledgeFrameRow = Nothing
        If all.TryGetValue(id, row) Then Return row
        Return Nothing
    End Function

End Class
