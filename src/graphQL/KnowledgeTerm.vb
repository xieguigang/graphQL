#Region "Microsoft.VisualBasic::79a8a9df66273007f61c618790f8c1fd, src\graphQL\KnowledgeTerm.vb"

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

    '   Total Lines: 118
    '    Code Lines: 87
    ' Comment Lines: 12
    '   Blank Lines: 19
    '     File Size: 4.41 KB


    ' Module KnowledgeTerm
    ' 
    '     Function: (+3 Overloads) CreateNiceTerm, UniqueHashCode
    ' 
    ' /********************************************************************************/

#End Region

Imports System.Runtime.CompilerServices
Imports System.Text
Imports graphQL.Graph
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.Data.NLP
Imports Microsoft.VisualBasic.ComponentModel.Collection.Generic
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.Data.Repository
Imports stdNum = System.Math

Public Module KnowledgeTerm

    <Extension>
    Public Function CreateNiceTerm(Of T As {New, INamedValue, DynamicPropertyBase(Of String)})(term As KnowledgeFrameRow, kb As GraphModel) As T
        If TypeOf kb Is EvidenceGraph Then
            Return term.CreateNiceTerm(Of T)(DirectCast(kb, EvidenceGraph))
        Else
            Return term.CreateNiceTerm(Of T)(DirectCast(kb, GraphPool))
        End If
    End Function

    ReadOnly internalKeys As Index(Of String) = {"knowledge_type", "source"}
    ReadOnly Name As Index(Of String) = {"name", "Name", "NAME"}

    ''' <summary>
    ''' 
    ''' </summary>
    ''' <typeparam name="T"></typeparam>
    ''' <param name="term"></param>
    ''' <param name="kb"></param>
    ''' <returns></returns>
    ''' <remarks>
    ''' this function has a special rule for the knowledge 
    ''' term its ``name`` field.
    ''' </remarks>
    <Extension>
    Public Function CreateNiceTerm(Of T As {New, INamedValue, DynamicPropertyBase(Of String)})(term As KnowledgeFrameRow, kb As EvidenceGraph) As T
        Dim nice As New T With {.Key = term.UniqeId}
        Dim terms As String()
        Dim w As Double()

        For Each key As String In From str As String
                                  In term.EnumerateKeys
                                  Where Not str Like internalKeys
            terms = term(key)

            If terms.Length = 1 Then
                nice(key) = terms(Scan0)
            Else
                w = (From str As String
                     In terms
                     Let vlist As Knowledge() = kb.GetMappingTerms(str).ToArray
                     Let score As Double = (Aggregate v As Knowledge
                                            In vlist
                                            Let vscore As Integer = v.mentions * (v.source.Count + 1)
                                            Into Sum(vscore))
                     Select score).ToArray

                If key Like KnowledgeTerm.Name Then
                    ' 规范名 = 证据权重 × 与其它候选名的共识度 × 平滑长度先验。
                    ' 旧的 6/nc 启发式强烈偏向短名（例如 H2O 会压过 water），
                    ' 与知识网络中「最常用名称」的实际语义不符。
                    nice(key) = terms(which.Max(CommonNameScore(terms, w)))
                Else
                    nice(key) = terms(which.Max(w))
                End If
            End If
        Next

        Return nice
    End Function

    <Extension>
    Public Function CreateNiceTerm(Of T As {New, INamedValue, DynamicPropertyBase(Of String)})(term As KnowledgeFrameRow, kb As GraphPool) As T
        Dim nice As New T With {.Key = term.UniqeId}
        Dim terms As String()
        Dim w As Double()

        For Each key As String In term.EnumerateKeys
            terms = term(key)

            If terms.Length = 1 Then
                nice(key) = terms(Scan0)
            Else
                w = (From str As String
                     In terms
                     Let v As Knowledge = kb.GetElementById(str)
                     Let score As Double = v.mentions * (v.source.Count + 1)
                     Select score).ToArray

                nice(key) = terms(which.Max(w))
            End If
        Next

        Return nice
    End Function

    ''' <summary>
    ''' Score candidate names by evidence weight, consensus with the other
    ''' candidate names and a smooth length prior. Unlike the old ``6/nc``
    ''' heuristic this does not systematically prefer very short strings.
    ''' </summary>
    Private Function CommonNameScore(terms As String(), w As Double()) As Double()
        Dim n As Integer = terms.Length
        Dim scores(n - 1) As Double
        Dim normalized(n - 1) As String

        For i As Integer = 0 To n - 1
            normalized(i) = TermNormalizer.Instance.LooseKey(terms(i))
        Next

        For i As Integer = 0 To n - 1
            Dim consensus As Double = 0.0
            Dim compared As Integer = 0

            For j As Integer = 0 To n - 1
                If i = j Then Continue For
                consensus += StringSimilarity.Blend(normalized(i), normalized(j))
                compared += 1
            Next

            If compared > 0 Then consensus /= CDbl(compared)

            Dim nameLength As Integer = If(terms(i) Is Nothing, 0, terms(i).Length)
            Dim lengthPrior As Double = If(nameLength < 3, 0.6,
                                           1.0 / (1.0 + 0.01 * stdNum.Abs(nameLength - 12)))
            Dim evidence As Double = If(i < w.Length, stdNum.Max(0.0, w(i)), 0.0)

            scores(i) = evidence * (0.6 + 0.4 * consensus) * lengthPrior
        Next

        Return scores
    End Function

    <Extension>
    Public Function UniqueHashCode(Of T As DynamicPropertyBase(Of String))(term As T, indexBy As String()) As Long
        Dim keys As New List(Of String)

        For Each key As String In indexBy
            Call keys.Add(term(key))
        Next

        Dim checksum As Integer = FNV1a.GetHashCode(keys)

        If checksum <= 0 Then
            checksum = stdNum.Abs(checksum)
            checksum += 3
        End If

        Return checksum
    End Function
End Module
