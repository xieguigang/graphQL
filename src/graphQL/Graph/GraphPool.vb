#Region "Microsoft.VisualBasic::abb66394ecea9b91ca7885adef703422, src\graphQL\Graph\GraphPool.vb"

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

    '   Total Lines: 207
    '    Code Lines: 156
    ' Comment Lines: 19
    '   Blank Lines: 32
    '     File Size: 8.21 KB


    '     Class GraphPool
    ' 
    '         Constructor: (+1 Overloads) Sub New
    ' 
    '         Function: ComputeIfAbsent, GetKnowledgeData, getVectorSet, Jaccard, Similar
    '                   topNFactor
    ' 
    '         Sub: AddKnowledge, addMetaData
    ' 
    ' 
    ' /********************************************************************************/

#End Region

Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.Math.LinearAlgebra

Namespace Graph

    ''' <summary>
    ''' 所有的信息词条都看作为网络之中的一个结点，主要用于总结发现新知识
    ''' </summary>
    Public Class GraphPool : Inherits GraphModel

        Sub New(knowledge As IEnumerable(Of Knowledge), links As IEnumerable(Of Association))
            Call Console.WriteLine("add nodes...")

            For Each kb As Knowledge In knowledge
                Call AddVertex(kb)
            Next

            Call Console.WriteLine("add links...")
            For Each link As Association In links
                Call Insert(link)
            Next
        End Sub

        ''' <summary>
        ''' 
        ''' </summary>
        ''' <param name="knowledge">term</param>
        ''' <param name="meta">
        ''' another knowledge data that associated 
        ''' with the given <paramref name="knowledge"/> 
        ''' term.
        ''' </param>
        ''' <param name="type">
        ''' the source reference of the <paramref name="knowledge"/> term,
        ''' and it also will be used as the data source of the other
        ''' meta data knowledge term and the association links.
        ''' </param>
        Public Sub AddKnowledge(knowledge As String, type As String, meta As Dictionary(Of String, String()), Optional selfReference As Boolean = True)
            Dim term As Knowledge = ComputeIfAbsent(knowledge, type, isSource:=True)
            Dim dbName As String = type

            Call term.AddReferenceSource(dbName)

            For Each info As KeyValuePair(Of String, String()) In meta
                If info.Value Is Nothing Then
                    Continue For
                Else
                    Call addMetaData(term, info.Key, dbName, info.Value)
                End If
            Next
        End Sub

        Private Sub addMetaData(term As Knowledge, type As String, dbName As String, info As String())
            For Each data As String In info
                If data.StringEmpty Then
                    Continue For
                End If

                Dim metadata As Knowledge = ComputeIfAbsent(data, type, isSource:=False)

                If metadata Is term Then
                    Continue For
                Else
                    Call metadata.AddReferenceSource(source:=dbName)
                End If

                ' metadata -> term
                Dim link As Association = QueryEdge(metadata.label, term.label)

                If Not link Is Nothing Then
                    link.weight += 1
                Else
                    link = New Association With {
                        .type = type,
                        .U = metadata,
                        .V = term,
                        .weight = 1
                    }
                    Call Me.Insert(link)
                End If

                Call link.AddReferenceSource(dbName)
            Next
        End Sub

        Private Function ComputeIfAbsent(term As String, type As String, isSource As Boolean) As Knowledge
            Dim vertex As Knowledge

            If Me.vertices.ContainsKey(term) Then
                vertex = Me.vertices(term)
            Else
                vertex = Me.AddVertex(term)
                vertex.type = type
            End If

            If vertex.type = type Then
                vertex.mentions += 3
            Else
                vertex.mentions += 1
            End If

            If isSource Then
                vertex.isMaster = True
            End If

            Return vertex
        End Function

        Public Iterator Function GetKnowledgeData(term As String) As IEnumerable(Of KnowledgeDescription)
            Dim knowledge As Knowledge = If(ExistVertex(term), vertices(term), Nothing)

            If knowledge Is Nothing Then
                Return
            End If

            For Each edge As Association In graphEdges
                If edge.V Is knowledge Then
                    Yield New KnowledgeDescription With {
                        .target = edge.U.label,
                        .confidence = edge.weight,
                        .type = edge.type,
                        .query = edge.V.label,
                        .relationship = Relationship.has,
                        .mentions = (edge.V.mentions, edge.U.mentions)
                    }
                ElseIf edge.U Is knowledge Then
                    Yield New KnowledgeDescription With {
                        .target = edge.V.label,
                        .confidence = edge.weight,
                        .type = edge.type,
                        .query = edge.U.label,
                        .relationship = Relationship.is,
                        .mentions = (edge.U.mentions, edge.V.mentions)
                    }
                End If
            Next
        End Function

        ''' <summary>
        ''' Measure the equivalence of two knowledge terms from the shared
        ''' attributes of their network neighbourhoods.
        ''' </summary>
        ''' <remarks>
        ''' The previous implementation mutated the compared dictionaries by
        ''' inserting the entity itself as an attribute, double-counted the
        ''' intersection in the union, truncated every field group to its top 5
        ''' attributes and used unnormalized weights. All of that is now handled by
        ''' the reusable weighted engine (see KnowledgeSimilarity), which applies
        ''' IDF rarity, field-group weights, Adamic-Adar and optional name/semantic
        ''' clues. The signature and the 0..1 return contract are unchanged so the
        ''' R# "similarity" export keeps working.
        ''' </remarks>
        Public Function Similar(x As String, y As String,
                                Optional weights As Dictionary(Of String, Double) = Nothing) As Double
            Return KnowledgeSimilarity.Similar(Me, x, y, weights)
        End Function

        ''' <summary>Explainable equivalence result (metrics, shared attributes, score).</summary>
        Public Function SimilarDetail(x As String, y As String,
                                      Optional weights As Dictionary(Of String, Double) = Nothing) As Microsoft.VisualBasic.Data.NLP.Knowledge.SimilarityDetail
            Return KnowledgeSimilarity.SimilarDetail(Me, x, y, weights)
        End Function

    End Class
End Namespace
