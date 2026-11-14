Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Text
Imports Microsoft.VisualBasic.Data.NLP
Imports Microsoft.VisualBasic.Data.NLP.Knowledge
Imports Microsoft.VisualBasic.Data.NLP.Word2Vec
Imports std = System.Math

''' <summary>
''' Composition root for the optional name / semantic clues.
''' </summary>
''' <remarks>
''' The KnowledgeGraph assembly only accepts delegates. This module - living in
''' the host application, which references all four lower-level libraries -
''' wires NLP normalization, fuzzy string matching and an optional word2vec
''' model into a SimilarityOptions instance. When no model file is available
''' the semantic metric stays disabled and the engine degrades to pure graph
''' structure, exactly as required.
''' </remarks>
Public Module SemanticFusion

    ''' <summary>
    ''' Name clue: exact match after Unicode/accent/case normalization wins;
    ''' otherwise a blend of Jaro-Winkler and normalized Levenshtein.
    ''' </summary>
    Public Function NameScore(termA As String, termB As String) As Double
        If String.IsNullOrEmpty(termA) OrElse String.IsNullOrEmpty(termB) Then
            Return 0.0
        End If

        Dim a As String = TermNormalizer.Instance.LooseKey(termA)
        Dim b As String = TermNormalizer.Instance.LooseKey(termB)

        If a.Length = 0 OrElse b.Length = 0 Then Return 0.0
        If String.Equals(a, b, StringComparison.Ordinal) Then Return 1.0

        Return StringSimilarity.Blend(a, b)
    End Function

    ''' <summary>
    ''' Build a fully assembled configuration.
    ''' </summary>
    ''' <param name="categoryWeights">
    ''' Field-group weights (the R# "weight" list). Missing categories fall back
    ''' to the default, and weights are rescaled to a mean of 1 so they cannot
    ''' silently zero-out or explode a group.
    ''' </param>
    ''' <param name="modelPath">Optional word2vec text model. Nothing disables semantics.</param>
    ''' <param name="threshold">Equivalence decision threshold.</param>
    Public Function CreateOptions(Optional categoryWeights As Dictionary(Of String, Double) = Nothing,
                                  Optional modelPath As String = Nothing,
                                  Optional threshold As Double = 0.45,
                                  Optional useIdf As Boolean = True) As SimilarityOptions
        Dim options As SimilarityOptions = SimilarityOptions.CreateDefault()

        options.CategoryWeights = NormalizeCategoryWeights(categoryWeights)
        options.EquivalenceThreshold = threshold
        options.UseIdf = useIdf
        options.NameSimilarity = AddressOf NameScore

        If Not String.IsNullOrEmpty(modelPath) Then
            Dim model As VectorModel = SemanticModelIO.LoadModel(modelPath)

            If model IsNot Nothing Then
                Dim semantic As ISemanticSimilarity = SemanticModelIO.AsSemanticModel(
                    model,
                    Function(term As String) As String
                        Return TermNormalizer.Instance.LooseKey(term)
                    End Function)

                If semantic.IsAvailable Then
                    options.SemanticSimilarity = Function(a As String, b As String) As Double
                                                     Return semantic.Similarity(a, b)
                                                 End Function
                    options.SemanticAvailable = True
                End If
            End If
        End If

        Return options
    End Function

    ''' <summary>
    ''' Rescale user-supplied category weights to a mean of 1.0, so that the
    ''' configured default weight for unspecified categories is comparable.
    ''' </summary>
    Public Function NormalizeCategoryWeights(weights As Dictionary(Of String, Double)) As Dictionary(Of String, Double)
        If weights Is Nothing OrElse weights.Count = 0 Then
            Return Nothing
        End If

        Dim total As Double = 0.0
        For Each item As KeyValuePair(Of String, Double) In weights
            If item.Value > 0.0 AndAlso Not Double.IsNaN(item.Value) Then
                total += item.Value
            End If
        Next

        If total <= 0.0 Then Return Nothing

        Dim scale As Double = CDbl(weights.Count) / total
        Dim result As New Dictionary(Of String, Double)(StringComparer.OrdinalIgnoreCase)()

        For Each item As KeyValuePair(Of String, Double) In weights
            result(item.Key) = std.Max(0.0, item.Value) * scale
        Next

        Return result
    End Function

    ''' <summary>Compact, stable cache key for a configuration.</summary>
    Public Function OptionsKey(categoryWeights As Dictionary(Of String, Double),
                               modelPath As String,
                               threshold As Double) As String
        Dim text As New StringBuilder()

        text.Append(threshold.ToString("F4", Globalization.CultureInfo.InvariantCulture))
        text.Append("|idf|").Append(If(modelPath, ""))

        If categoryWeights IsNot Nothing Then
            Dim keys As New List(Of String)(categoryWeights.Keys)
            keys.Sort(StringComparer.Ordinal)

            For Each key As String In keys
                text.Append("|").Append(key).Append("=")
                text.Append(categoryWeights(key).ToString("F4", Globalization.CultureInfo.InvariantCulture))
            Next
        End If

        Return text.ToString()
    End Function

End Module
