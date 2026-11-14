Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Text
Imports System.Text.Json
Imports graphQL.Graph
Imports Microsoft.VisualBasic.Data.NLP.Knowledge

''' <summary>
''' Serializable summary of a knowledge-network analysis pass; used by the R#
''' exports and by the console evaluation/reporting tool.
''' </summary>
Public Class KnowledgeNetworkReport

    Public Property GeneratedAt As String = ""
    Public Property Summary As New NetworkSummary()
    Public Property AliasGroups As New List(Of AliasGroup)()
    Public Property Ontology As New List(Of OntologyLink)()
    Public Property NodeScores As New List(Of NodeScore)()
    Public Property Hubs As New List(Of AttributeScore)()
    Public Property Recommendations As New List(Of RecommendedLink)()
    Public Property Edges As New List(Of NetworkEdgeRecord)()

    Public Function ToJson() As String
        Dim options As New JsonSerializerOptions With {
            .WriteIndented = True
        }
        Return JsonSerializer.Serialize(Me, options)
    End Function

    ''' <summary>Human-readable console report.</summary>
    Public Function ToText() As String
        Dim text As New StringBuilder()

        text.AppendLine($"knowledge network report @ {GeneratedAt}")
        text.AppendLine(New String("="c, 60))
        text.AppendLine(Summary.ToText())
        text.AppendLine($"alias groups     : {AliasGroups.Count}")

        For Each group As AliasGroup In AliasGroups
            text.AppendLine($"  - {group}")
        Next

        text.AppendLine($"ontology links   : {Ontology.Count}")
        For Each link As OntologyLink In Ontology
            text.AppendLine($"  - {link}")
        Next

        text.AppendLine($"recommendations  : {Recommendations.Count}")
        Return text.ToString()
    End Function

    ''' <summary>
    ''' Write the JSON report and a per-node CSV next to it. Parent folders are
    ''' created automatically.
    ''' </summary>
    Public Sub Save(path As String)
        If String.IsNullOrEmpty(path) Then Return

        Dim folder As String = System.IO.Path.GetDirectoryName(path)
        If Not String.IsNullOrEmpty(folder) AndAlso Not System.IO.Directory.Exists(folder) Then
            Call System.IO.Directory.CreateDirectory(folder)
        End If

        Call System.IO.File.WriteAllText(path, ToJson(), Encoding.UTF8)

        Dim csvPath As String = System.IO.Path.ChangeExtension(path, ".csv")
        Dim csv As New StringBuilder()
        csv.AppendLine("entity_id,name,degree,pagerank,betweenness,component,community")

        For Each node As NodeScore In NodeScores
            csv.AppendLine($"{node.EntityId},{node.Name},{node.Degree}," &
                           $"{node.PageRank.ToString("F6")},{node.Betweenness.ToString("F6")}," &
                           $"{node.ComponentId},{node.CommunityId}")
        Next

        Call System.IO.File.WriteAllText(csvPath, csv.ToString(), Encoding.UTF8)
    End Sub

    Public Overrides Function ToString() As String
        Return $"report: {Summary}, aliases={AliasGroups.Count}, ontology={Ontology.Count}"
    End Function

End Class

''' <summary>Assemble a complete report from a GraphModel.</summary>
Public Module KnowledgeNetworkReportBuilder

    Public Function Build(kb As GraphModel,
                          Optional topN As Integer = 20,
                          Optional sampleLimit As Integer = 200,
                          Optional modelPath As String = Nothing,
                          Optional threshold As Double = 0.20) As KnowledgeNetworkReport
        If kb Is Nothing Then Throw New ArgumentNullException(NameOf(kb))

        Dim analysis As NetworkAnalysisResult = KnowledgeSimilarity.AnalyzeNetwork(kb, topN, sampleLimit)
        Dim groups As List(Of AliasGroup) = KnowledgeSimilarity.EquivalentGroups(kb, threshold,
                                                                               Nothing, modelPath)
        Dim ontology As List(Of OntologyLink) = KnowledgeSimilarity.InferOntology(kb)

        Dim report As New KnowledgeNetworkReport With {
            .GeneratedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            .Summary = analysis.Summary,
            .AliasGroups = groups,
            .Ontology = ontology,
            .NodeScores = analysis.Nodes,
            .Hubs = analysis.Hubs,
            .Edges = analysis.Edges
        }

        ' Attach recommendations for the most influential entities.
        Dim ranked As New List(Of NodeScore)(analysis.Nodes)
        ranked.Sort(Function(a As NodeScore, b As NodeScore)
                        Return b.PageRank.CompareTo(a.PageRank)
                    End Function)

        Dim limit As Integer = Math.Min(5, ranked.Count)
        For i As Integer = 0 To limit - 1
            Call report.Recommendations.AddRange(
                KnowledgeSimilarity.Recommend(kb, ranked(i).Name, topN))
        Next

        Return report
    End Function

End Module
