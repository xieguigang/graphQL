#Region "Microsoft.VisualBasic::f6e05728dfc18cc488cbc99e6e780df7, src\graphR\Query.vb"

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

    '   Total Lines: 160
    '    Code Lines: 104
    ' Comment Lines: 37
    '   Blank Lines: 19
    '     File Size: 6.18 KB


    ' Module Query
    ' 
    '     Function: getKnowledge, ignoreEvidenceLink, insert, isEquals, join
    ' 
    ' /********************************************************************************/

#End Region

Imports graphQL
Imports graphQL.Graph
Imports Microsoft.VisualBasic.Data.NLP.Knowledge
Imports Microsoft.VisualBasic.ApplicationServices.Debugging.Logging
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Components
Imports SMRUCC.Rsharp.Runtime.Internal.Object
Imports SMRUCC.Rsharp.Runtime.Interop
Imports SMRUCC.Rsharp.Runtime.Vectorization
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

''' <summary>
''' graph database knowledge data query and insert
''' </summary>
<Package("Query")>
Public Module Query

    ''' <summary>
    ''' insert a knowledge node into the graph pool
    ''' </summary>
    ''' <param name="knowledge"></param>
    ''' <param name="meta"></param>
    ''' <param name="selfReference">
    ''' the database graph link can be build internal the identical database source
    ''' </param>
    ''' <param name="env"></param>
    ''' <returns></returns>
    <ExportAPI("insert")>
    Public Function insert(kb As GraphModel, knowledge As String, type As String,
                           Optional meta As list = Nothing,
                           Optional selfReference As Boolean = True,
                           Optional env As Environment = Nothing) As Object

        If knowledge.StringEmpty Then
            Call env.AddMessage({
                $"empty reference term of the knowledge data!",
                $"type: {type}",
                $"meta: {jsonlite.toJSON(meta, env)}"
            }, MSG_TYPES.WRN)
            Return Nothing
        End If

        Dim err As Message = Nothing
        Dim metadata As Dictionary(Of String, String()) = meta.AsGeneric(Of String())(env, err:=err)

        If metadata Is Nothing AndAlso Not err Is Nothing Then
            Return err
        ElseIf TypeOf kb Is GraphPool Then
            Call DirectCast(kb, GraphPool).AddKnowledge(knowledge, type, metadata, selfReference)
        ElseIf TypeOf kb Is EvidenceGraph Then
            Call DirectCast(kb, EvidenceGraph).AddKnowledge(knowledge, type, metadata, selfReference)
        Else
            Throw New NotImplementedException
        End If

        Return kb
    End Function

    ''' <summary>
    ''' ignores the given data types when build graph links.
    ''' </summary>
    ''' <param name="kb"></param>
    ''' <param name="ignores"></param>
    ''' <returns></returns>
    <ExportAPI("ignore.evidenceLink")>
    Public Function ignoreEvidenceLink(kb As EvidenceGraph, <RRawVectorArgument> ignores As Object) As EvidenceGraph
        Dim types As String() = CLRVector.asCharacter(ignores)

        For Each type As String In types
            Call kb.AddIgnores(type)
        Next

        Return kb
    End Function

    <ExportAPI("join")>
    Public Function join(kb1 As GraphModel, kb2 As GraphModel) As GraphModel
        If kb1 Is Nothing Then
            Return kb2
        ElseIf kb2 Is Nothing Then
            Return kb1
        Else
            Return kb1.JoinGraph(kb2)
        End If
    End Function

    ''' <summary>
    ''' query knowledge data for a given term
    ''' </summary>
    ''' <param name="kb"></param>
    ''' <param name="term"></param>
    ''' <param name="cutoff"></param>
    ''' <returns></returns>
    <ExportAPI("query")>
    <RApiReturn(GetType(KnowledgeDescription))>
    Public Function getKnowledge(kb As GraphModel, term As String,
                                 Optional cutoff As Double = 0,
                                 Optional env As Environment = Nothing) As Object

        If kb Is Nothing Then
            Return RInternal.debug.stop("the required knowledge database can not be nothing!", env)
        ElseIf TypeOf kb Is GraphPool Then
            Dim data = DirectCast(kb, GraphPool) _
                .GetKnowledgeData(term) _
                .Where(Function(i) i.confidence >= cutoff) _
                .ToArray

            Return data
        ElseIf TypeOf kb Is EvidenceGraph Then
            Dim evidences As EvidenceGraph = DirectCast(kb, EvidenceGraph)
            Dim entities As Knowledge() = evidences.GetMappingTerms(term).ToArray
            Dim output As New list With {.slots = New Dictionary(Of String, Object)}

            For Each node As Knowledge In entities
                Dim evidenceList As New list With {.slots = New Dictionary(Of String, Object)}
                Dim evidenceRaw = evidences.evidences.LoadEvidenceData(node.evidence).ToArray

                For Each item In evidenceRaw
                    Call evidenceList.add(item.Key, item.Value)
                Next

                Dim nodeData As New list With {
                    .slots = New Dictionary(Of String, Object) From {
                        {NameOf(Knowledge.mentions), node.mentions},
                        {NameOf(Knowledge.source), node.source.ToArray},
                        {NameOf(Knowledge.label), node.label},
                        {NameOf(Knowledge.type), node.type},
                        {NameOf(Knowledge.evidence), evidenceList}
                    }
                }
            Next

            Return output
        Else
            Return Message.InCompatibleType(GetType(GraphPool), kb.GetType, env)
        End If
    End Function

    ''' <summary>
    ''' measure the similarity or identical between two 
    ''' knowledge terms based on the knowledge network 
    ''' that we've build.
    ''' </summary>
    ''' <param name="kb"></param>
    ''' <param name="x"></param>
    ''' <param name="y"></param>
    ''' <param name="weight"></param>
    ''' <param name="env"></param>
    ''' <returns></returns>
    <ExportAPI("similarity")>
    Public Function isEquals(kb As GraphPool, x As String, y As String,
                             <RListObjectArgument>
                             Optional weight As list = Nothing,
                             Optional env As Environment = Nothing) As Double

        Return kb.Similar(x, y, weight.AsGeneric(Of Double)(env))
    End Function

    ''' <summary>
    ''' Explainable equivalence result: component metrics, per-field scores,
    ''' shared attributes, p-value and the final decision.
    ''' </summary>
    <ExportAPI("similarity_detail")>
    Public Function similarityDetail(kb As GraphModel, x As String, y As String,
                                     <RListObjectArgument>
                                     Optional weight As list = Nothing,
                                     Optional threshold As Double = 0.20,
                                     Optional env As Environment = Nothing) As Object

        If kb Is Nothing Then
            Return RInternal.debug.stop("the required knowledge database can not be nothing!", env)
        End If

        Dim detail As SimilarityDetail = KnowledgeSimilarity.SimilarDetail(
            kb, x, y, weight.AsGeneric(Of Double)(env), Nothing, threshold)

        Return DetailToList(detail)
    End Function

    Private Function DetailToList(detail As SimilarityDetail) As list
        Dim metrics As New list With {.slots = New Dictionary(Of String, Object)}
        Dim categories As New list With {.slots = New Dictionary(Of String, Object)}

        For Each item In detail.Metrics
            Call metrics.add(item.Key, item.Value)
        Next
        For Each item In detail.CategoryScores
            Call categories.add(item.Key, item.Value)
        Next

        Return New list With {
            .slots = New Dictionary(Of String, Object) From {
                {"query", detail.Query},
                {"target", detail.Target},
                {"score", detail.Score},
                {"equivalent", detail.IsEquivalent},
                {"shared", detail.CommonNeighbors},
                {"degree", New Integer() {detail.DegreeA, detail.DegreeB}},
                {"pvalue", detail.PValue},
                {"attributes", detail.SharedAttributes},
                {"metrics", metrics},
                {"categories", categories}
            }
        }
    End Function

    ''' <summary>Boolean equivalence decision at a configurable threshold.</summary>
    <ExportAPI("is_equivalent")>
    Public Function isEquivalent(kb As GraphModel, x As String, y As String,
                                 Optional threshold As Double = 0.20) As Boolean
        If kb Is Nothing Then Return False
        Return KnowledgeSimilarity.IsEquivalent(kb, x, y, threshold)
    End Function

    ''' <summary>Top-N alias candidates for a knowledge term.</summary>
    <ExportAPI("find_aliases")>
    Public Function findAliases(kb As GraphModel, x As String,
                                Optional topN As Integer = 20,
                                <RListObjectArgument>
                                Optional weight As list = Nothing,
                                Optional env As Environment = Nothing) As Object
        If kb Is Nothing Then
            Return RInternal.debug.stop("the required knowledge database can not be nothing!", env)
        End If

        Dim found As List(Of SimilarityDetail) = KnowledgeSimilarity.FindAliases(
            kb, x, topN, weight.AsGeneric(Of Double)(env))
        Dim names(found.Count - 1) As String
        Dim scores(found.Count - 1) As Double
        Dim sharedCount(found.Count - 1) As Integer

        For i As Integer = 0 To found.Count - 1
            names(i) = found(i).Target
            scores(i) = found(i).Score
            sharedCount(i) = found(i).CommonNeighbors
        Next

        Return New list With {
            .slots = New Dictionary(Of String, Object) From {
                {"name", names},
                {"score", scores},
                {"shared", sharedCount}
            }
        }
    End Function

    ''' <summary>Discover alias groups with canonical names and confidence.</summary>
    <ExportAPI("equivalent_groups")>
    Public Function equivalentGroups(kb As GraphModel,
                                     Optional threshold As Double = 0.20,
                                     <RListObjectArgument>
                                     Optional weight As list = Nothing,
                                     Optional significance As Integer = 0,
                                     Optional env As Environment = Nothing) As Object
        If kb Is Nothing Then
            Return RInternal.debug.stop("the required knowledge database can not be nothing!", env)
        End If

        Dim groups As List(Of AliasGroup) = KnowledgeSimilarity.EquivalentGroups(
            kb, threshold, weight.AsGeneric(Of Double)(env), Nothing, significance)
        Dim canonical(groups.Count - 1) As String
        Dim sizes(groups.Count - 1) As Integer
        Dim confidence(groups.Count - 1) As Double
        Dim members(groups.Count - 1) As Object

        For i As Integer = 0 To groups.Count - 1
            canonical(i) = groups(i).CanonicalName
            sizes(i) = groups(i).Size
            confidence(i) = groups(i).Confidence
            members(i) = groups(i).Names
        Next

        Return New list With {
            .slots = New Dictionary(Of String, Object) From {
                {"canonical", canonical},
                {"size", sizes},
                {"confidence", confidence},
                {"members", members}
            }
        }
    End Function

    ''' <summary>Two-hop related entities / missing attributes.</summary>
    <ExportAPI("recommend")>
    Public Function recommend(kb As GraphModel, x As String,
                              Optional topN As Integer = 20,
                              Optional attributes As Boolean = False) As Object
        If kb Is Nothing Then Return Nothing

        Dim found As List(Of RecommendedLink) = KnowledgeSimilarity.Recommend(kb, x, topN, attributes)
        Dim names(found.Count - 1) As String
        Dim scores(found.Count - 1) As Double
        Dim reasons(found.Count - 1) As String

        For i As Integer = 0 To found.Count - 1
            names(i) = found(i).Name
            scores(i) = found(i).Score
            reasons(i) = found(i).Reason
        Next

        Return New list With {
            .slots = New Dictionary(Of String, Object) From {
                {"name", names},
                {"score", scores},
                {"reason", reasons}
            }
        }
    End Function

    ''' <summary>
    ''' Full knowledge-network analysis report as a JSON string
    ''' (communities, PageRank, betweenness, hubs, aliases, ontology links).
    ''' </summary>
    <ExportAPI("network_report")>
    Public Function networkReport(kb As GraphModel,
                                  Optional topN As Integer = 20,
                                  Optional sampleLimit As Integer = 200) As String
        If kb Is Nothing Then Return "{}"

        Dim report As KnowledgeNetworkReport = KnowledgeNetworkReportBuilder.Build(kb, topN, sampleLimit)
        Return report.ToJson()
    End Function

    ''' <summary>Write the analysis report (JSON + per-node CSV) to disk.</summary>
    <ExportAPI("save_report")>
    Public Function saveReport(kb As GraphModel, file As String,
                               Optional topN As Integer = 20,
                               Optional sampleLimit As Integer = 200) As String
        If kb Is Nothing OrElse file.StringEmpty Then Return Nothing

        Dim report As KnowledgeNetworkReport = KnowledgeNetworkReportBuilder.Build(kb, topN, sampleLimit)
        Call report.Save(file)
        Return file
    End Function

End Module
