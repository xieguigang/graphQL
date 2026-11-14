Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports graphQL.Graph
Imports Microsoft.VisualBasic.Data.NLP.Knowledge

''' <summary>
''' Public facade for equivalence scoring and knowledge-network analysis.
''' </summary>
''' <remarks>
''' The adapter and the weighted engine are cached per GraphModel instance and
''' invalidated automatically when the graph size changes (a node or an edge
''' was added). This removes the old O(E) full-edge scan on every similarity
''' query while never serving a stale view after AddKnowledge.
''' </remarks>
Public Module KnowledgeSimilarity

    Private NotInheritable Class CachedView
        Public Property Adapter As BipartiteViewAdapter
        Public Property Engine As BipartiteSimilarityEngine
        Public Property OptionsKey As String = ""
        Public Property VertexCount As Integer
        Public Property EdgeCount As Integer
    End Class

    ' Module members are implicitly Shared in VB; the keyword is not allowed here.
    Private ReadOnly cache As New Dictionary(Of GraphModel, CachedView)()
    Private ReadOnly cacheLock As New Object()

    ''' <summary>Drop cached views for a graph (also useful after bulk edits).</summary>
    Public Sub Invalidate(kb As GraphModel)
        If kb Is Nothing Then Return

        SyncLock cacheLock
            If cache.ContainsKey(kb) Then
                Call cache.Remove(kb)
            End If
        End SyncLock
    End Sub

    Private Function GetCached(kb As GraphModel, vertexCount As Integer, edgeCount As Integer) As CachedView
        Dim entry As CachedView = Nothing

        SyncLock cacheLock
            If cache.TryGetValue(kb, entry) AndAlso
               entry.VertexCount = vertexCount AndAlso
               entry.EdgeCount = edgeCount Then
                Return entry
            End If

            entry = New CachedView With {
                .Adapter = New BipartiteViewAdapter(kb),
                .VertexCount = vertexCount,
                .EdgeCount = edgeCount
            }
            cache(kb) = entry
            Return entry
        End SyncLock
    End Function

    ''' <summary>Get (or build) the bipartite adapter for a graph.</summary>
    Public Function GetAdapter(kb As GraphModel) As BipartiteViewAdapter
        If kb Is Nothing Then Throw New ArgumentNullException(NameOf(kb))

        Dim size = kb.size
        Return GetCached(kb, size.vertex, size.edges).Adapter
    End Function

    ''' <summary>Get (or build) the weighted similarity engine for a configuration.</summary>
    Public Function GetEngine(kb As GraphModel,
                              Optional categoryWeights As Dictionary(Of String, Double) = Nothing,
                              Optional modelPath As String = Nothing,
                              Optional threshold As Double = 0.20) As BipartiteSimilarityEngine
        If kb Is Nothing Then Throw New ArgumentNullException(NameOf(kb))

        Dim size = kb.size
        Dim entry As CachedView = GetCached(kb, size.vertex, size.edges)
        Dim key As String = SemanticFusion.OptionsKey(categoryWeights, modelPath, threshold)

        SyncLock cacheLock
            If entry.Engine Is Nothing OrElse entry.OptionsKey <> key Then
                Dim options As SimilarityOptions = SemanticFusion.CreateOptions(categoryWeights,
                                                                              modelPath,
                                                                              threshold)
                entry.Engine = New BipartiteSimilarityEngine(entry.Adapter.View, options)
                entry.OptionsKey = key
            End If

            Return entry.Engine
        End SyncLock
    End Function

    ''' <summary>
    ''' Scalar equivalence score in [0, 1]. Signature-compatible replacement for
    ''' the original GraphPool.Similar; the R# "similarity" export keeps working.
    ''' </summary>
    Public Function Similar(kb As GraphModel, x As String, y As String,
                            Optional weights As Dictionary(Of String, Double) = Nothing,
                            Optional modelPath As String = Nothing) As Double
        If kb Is Nothing OrElse String.IsNullOrEmpty(x) OrElse String.IsNullOrEmpty(y) Then
            Return 0.0
        End If

        Return GetEngine(kb, weights, modelPath).ScoreByName(x, y)
    End Function

    ''' <summary>Full explainable comparison result.</summary>
    Public Function SimilarDetail(kb As GraphModel, x As String, y As String,
                                  Optional weights As Dictionary(Of String, Double) = Nothing,
                                  Optional modelPath As String = Nothing,
                                  Optional threshold As Double = 0.20) As SimilarityDetail
        If kb Is Nothing Then Throw New ArgumentNullException(NameOf(kb))

        Return GetEngine(kb, weights, modelPath, threshold).ComputeByName(x, y)
    End Function

    ''' <summary>Boolean equivalence decision at the configured threshold.</summary>
    Public Function IsEquivalent(kb As GraphModel, x As String, y As String,
                                Optional threshold As Double = 0.20) As Boolean
        Return SimilarDetail(kb, x, y, Nothing, Nothing, threshold).IsEquivalent
    End Function

    ''' <summary>Best alias candidates for one term, ranked by fused score.</summary>
    Public Function FindAliases(kb As GraphModel, x As String,
                                Optional topN As Integer = 20,
                                Optional weights As Dictionary(Of String, Double) = Nothing,
                                Optional modelPath As String = Nothing) As List(Of SimilarityDetail)
        If kb Is Nothing OrElse String.IsNullOrEmpty(x) Then
            Return New List(Of SimilarityDetail)()
        End If

        Dim engine As BipartiteSimilarityEngine = GetEngine(kb, weights, modelPath)
        Dim id As Integer = engine.View.FindEntityByName(x)

        If id < 0 Then Return New List(Of SimilarityDetail)()
        Return engine.FindCandidates(id, topN)
    End Function

    ''' <summary>Discover transitive-closure alias groups with canonical names.</summary>
    Public Function EquivalentGroups(kb As GraphModel,
                                     Optional threshold As Double = 0.20,
                                     Optional weights As Dictionary(Of String, Double) = Nothing,
                                     Optional modelPath As String = Nothing,
                                     Optional significanceIterations As Integer = 0) As List(Of AliasGroup)
        If kb Is Nothing Then Throw New ArgumentNullException(NameOf(kb))

        Dim engine As BipartiteSimilarityEngine = GetEngine(kb, weights, modelPath, threshold)
        Dim adapter As BipartiteViewAdapter = GetAdapter(kb)
        Dim options As AliasDiscoveryOptions = adapter.CreateDiscoveryOptions()

        options.MinimumScore = threshold
        options.PermutationIterations = significanceIterations

        Dim discovery As New SynonymDiscovery(engine, options, adapter.Model)
        Return discovery.Discover()
    End Function

    ''' <summary>Community / centrality / component / hub analysis.</summary>
    Public Function AnalyzeNetwork(kb As GraphModel,
                                   Optional topN As Integer = 20,
                                   Optional sampleLimit As Integer = 200) As NetworkAnalysisResult
        If kb Is Nothing Then Throw New ArgumentNullException(NameOf(kb))
        Return NetworkAnalysis.Analyze(GetAdapter(kb).View, topN, sampleLimit)
    End Function

    ''' <summary>Infer Is-A / sibling / related links.</summary>
    Public Function InferOntology(kb As GraphModel,
                                  Optional maxRelations As Integer = 20000) As List(Of OntologyLink)
        If kb Is Nothing Then Throw New ArgumentNullException(NameOf(kb))

        Dim adapter As BipartiteViewAdapter = GetAdapter(kb)
        Dim engine As BipartiteSimilarityEngine = GetEngine(kb)

        Return OntologyAndRecommend.InferOntology(adapter.View, engine,
                                                  maxRelations:=maxRelations)
    End Function

    ''' <summary>Two-hop related entities and missing-attribute recommendations.</summary>
    Public Function Recommend(kb As GraphModel, x As String,
                              Optional topN As Integer = 20,
                              Optional includeAttributes As Boolean = False) As List(Of RecommendedLink)
        If kb Is Nothing OrElse String.IsNullOrEmpty(x) Then
            Return New List(Of RecommendedLink)()
        End If

        Dim adapter As BipartiteViewAdapter = GetAdapter(kb)
        Dim engine As BipartiteSimilarityEngine = GetEngine(kb)
        Dim id As Integer = adapter.EntityIdOf(x)

        If id < 0 Then Return New List(Of RecommendedLink)()

        Dim result As List(Of RecommendedLink) =
            OntologyAndRecommend.RecommendRelatedEntities(adapter.View, engine, id, topN)

        If includeAttributes Then
            Call result.AddRange(OntologyAndRecommend.RecommendAttributes(adapter.View, engine, id, topN))
        End If

        Return result
    End Function

End Module
