Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports graphQL.Graph
Imports Microsoft.VisualBasic.Data.NLP.Knowledge
Imports std = System.Math

' NOTE: no Namespace declaration. The project RootNamespace is "graphQL",
' so this type lives at graphQL.BipartiteViewAdapter, just like the existing
' root-level KnowledgeTerm / CreateNetwork modules.

''' <summary>
''' Adapts a graphQL <see cref="GraphModel"/> (GraphPool or EvidenceGraph) to
''' the reusable <see cref="KnowledgeGraph"/> bipartite model.
''' </summary>
''' <remarks>
''' Every Association is interpreted as "U is an attribute of entity V":
''' in GraphPool edges are built as metadata -> term, and in EvidenceGraph the
''' U endpoint is the referenced knowledge term. The attribute key is
''' "category:value" so that the field group survives even when the same value
''' appears under different categories, while the display name stays the raw
''' value. Edge weights (mention counts) are preserved via AddWeightedEdge.
'''
''' The graph is materialized once; all subsequent analysis works against the
''' cached KnowledgeGraph, so a similarity query no longer scans every edge.
''' </remarks>
Public NotInheritable Class BipartiteViewAdapter

    Private ReadOnly _model As New KnowledgeGraph()
    Private ReadOnly _source As GraphModel
    Private ReadOnly _entityIds As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
    Private ReadOnly _attributeIds As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
    Private ReadOnly _prior As New Dictionary(Of Integer, Double)()

    ''' <summary>The materialized bipartite model (also an IBipartiteView).</summary>
    Public ReadOnly Property Model As KnowledgeGraph
        Get
            Return _model
        End Get
    End Property

    ''' <summary>Typed as the abstraction so downstream algorithms stay reusable.</summary>
    Public ReadOnly Property View As IBipartiteView
        Get
            Return _model
        End Get
    End Property

    Public ReadOnly Property Source As GraphModel
        Get
            Return _source
        End Get
    End Property

    Public ReadOnly Property EntityCount As Integer
        Get
            Return _entityIds.Count
        End Get
    End Property

    Public ReadOnly Property AttributeCount As Integer
        Get
            Return _attributeIds.Count
        End Get
    End Property

    Public Sub New(source As GraphModel)
        If source Is Nothing Then
            Throw New ArgumentNullException(NameOf(source))
        End If

        _source = source

        ' Master nodes are the source entities. Registering them first also
        ' keeps isolated entities queryable.
        For Each term As Knowledge In source.vertex
            If term IsNot Nothing AndAlso term.isMaster AndAlso Not String.IsNullOrEmpty(term.label) Then
                Call GetOrAddEntity(term.label, term)
            End If
        Next

        For Each link As Association In source.graphEdges
            If link Is Nothing OrElse link.U Is Nothing OrElse link.V Is Nothing Then
                Continue For
            End If

            Dim entityLabel As String = link.V.label
            Dim attributeLabel As String = link.U.label

            If String.IsNullOrEmpty(entityLabel) OrElse String.IsNullOrEmpty(attributeLabel) Then
                Continue For
            End If
            If String.Equals(entityLabel, attributeLabel, StringComparison.Ordinal) Then
                Continue For
            End If

            Dim category As String = If(link.type, "")
            Dim key As String = category & ":" & attributeLabel
            Dim entityId As Integer = GetOrAddEntity(entityLabel, link.V)
            Dim attrId As Integer = GetOrAddAttribute(key, category, attributeLabel)
            Dim weight As Double = If(link.weight > 0.0, link.weight, 1.0)

            Call _model.AddWeightedEdge(entityId, attrId, weight)
        Next
    End Sub

    Private Function GetOrAddEntity(label As String, node As Knowledge) As Integer
        Dim id As Integer = -1

        If _entityIds.TryGetValue(label, id) Then
            Dim observed As Double = PriorOf(node)
            If observed > _prior(id) Then _prior(id) = observed
            Return id
        End If

        Dim entityType As String = If(node Is Nothing, "", If(node.type, ""))
        id = _model.AddEntity(label, DetectLanguage(label), entityType)
        _entityIds(label) = id
        _prior(id) = PriorOf(node)

        Return id
    End Function

    Private Function GetOrAddAttribute(key As String, category As String, displayValue As String) As Integer
        Dim id As Integer = -1

        If _attributeIds.TryGetValue(key, id) Then
            Return id
        End If

        id = _model.AddAttribute(key, category)
        _attributeIds(key) = id

        ' Keep the human-readable value as the display name; the composite key
        ' remains the uniqueness key inside KnowledgeGraph.
        Dim attrNode As AttributeNode = _model.GetAttribute(id)
        If attrNode IsNot Nothing Then
            attrNode.Name = displayValue
        End If

        Return id
    End Function

    ''' <summary>Resolve a knowledge term to an entity id; -1 when unknown.</summary>
    Public Function EntityIdOf(label As String) As Integer
        If String.IsNullOrEmpty(label) Then Return -1

        Dim id As Integer = -1
        If _entityIds.TryGetValue(label, id) Then
            Return id
        End If
        Return _model.ViewFindEntityByName(label)
    End Function

    ''' <summary>Mention / source prior used when selecting canonical names.</summary>
    Public Function EntityPrior(entityId As Integer) As Double
        Dim value As Double = 0.0
        If _prior.TryGetValue(entityId, value) Then Return value
        Return 0.0
    End Function

    ''' <summary>Discovery options pre-wired with the adapter's entity priors.</summary>
    Public Function CreateDiscoveryOptions() As AliasDiscoveryOptions
        Dim languagePrior As New Dictionary(Of String, Double)(StringComparer.OrdinalIgnoreCase) From {
            {"en", 0.15},
            {"zh", 0.10},
            {"formula", 0.0}
        }

        Return New AliasDiscoveryOptions With {
            .EntityPrior = AddressOf EntityPrior,
            .LanguagePrior = languagePrior,
            .PermutationIterations = 0,
            .MinimumScore = 0.45,
            .MinimumSharedAttributes = 1,
            .MaxCandidates = 200000
        }
    End Function

    Private Shared Function PriorOf(node As Knowledge) As Double
        If node Is Nothing Then Return 0.0

        Dim mentions As Integer = std.Max(0, node.mentions)
        Dim sources As Integer = If(node.source Is Nothing, 0, node.source.Count)

        Return CDbl(mentions) * (1.0 + CDbl(sources))
    End Function

    ''' <summary>Coarse language detection used only as a canonical-name prior.</summary>
    Private Shared Function DetectLanguage(text As String) As String
        If String.IsNullOrEmpty(text) Then Return ""

        Dim hasCjk As Boolean = False
        Dim digits As Integer = 0
        Dim letters As Integer = 0

        For Each ch As Char In text
            Dim code As Integer = AscW(ch)

            If code >= &H4E00 AndAlso code <= &H9FFF Then
                hasCjk = True
            ElseIf Char.IsDigit(ch) Then
                digits += 1
            ElseIf Char.IsLetter(ch) Then
                letters += 1
            End If
        Next

        If hasCjk Then Return "zh"
        If digits > 0 AndAlso letters > 0 AndAlso text.Length <= 16 Then Return "formula"
        Return "en"
    End Function

End Class
