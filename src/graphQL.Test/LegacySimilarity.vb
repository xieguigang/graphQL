Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports graphQL
Imports graphQL.Graph

''' <summary>
''' Faithful copy of the ORIGINAL GraphPool.Similarity implementation, kept
''' only as an A/B baseline for the evaluation console. It is intentionally
''' NOT used by production code.
''' </summary>
''' <remarks>
''' Historical behaviour reproduced on purpose, including its defects:
''' * every field group was truncated to its top 5 attributes;
''' * Jaccard inserted the entity itself into the compared dictionaries;
''' * the union double-counted the intersection;
''' * weights were applied without normalization and missing keys became 0;
''' * the score used the unbounded ``totalMentions * confidence * 10`` value,
'''   which is now exposed as KnowledgeDescription.rawScore.
''' </remarks>
Public Module LegacySimilarity

    Public Function Similar(kb As GraphPool, x As String, y As String,
                            Optional weights As Dictionary(Of String, Double) = Nothing) As Double
        Dim v1 As Dictionary(Of String, Dictionary(Of String, KnowledgeDescription)) =
            GetVectorSet(kb.GetKnowledgeData(x))
        Dim v2 As Dictionary(Of String, Dictionary(Of String, KnowledgeDescription)) =
            GetVectorSet(kb.GetKnowledgeData(y))

        Dim allGroups As New HashSet(Of String)(v1.Keys, StringComparer.Ordinal)
        allGroups.UnionWith(v2.Keys)

        Dim groups As String() = New List(Of String)(allGroups).ToArray()
        If groups.Length = 0 Then Return 0.0

        Dim scores(groups.Length - 1) As Double

        For i As Integer = 0 To groups.Length - 1
            Dim a As Dictionary(Of String, KnowledgeDescription) = Nothing
            Dim b As Dictionary(Of String, KnowledgeDescription) = Nothing

            If v1.ContainsKey(groups(i)) Then a = v1(groups(i))
            If v2.ContainsKey(groups(i)) Then b = v2(groups(i))

            scores(i) = Jaccard(a, b)
        Next

        If weights Is Nothing OrElse weights.Count = 0 Then
            Dim total As Double = 0.0
            For Each value As Double In scores
                total += value
            Next
            Return total / CDbl(scores.Length)
        End If

        Dim weighted As Double = 0.0
        For i As Integer = 0 To groups.Length - 1
            Dim weight As Double = 0.0
            If weights.ContainsKey(groups(i)) Then weight = weights(groups(i))
            weighted += weight * scores(i)
        Next

        Return weighted
    End Function

    Private Function GetVectorSet(list As IEnumerable(Of KnowledgeDescription)) As Dictionary(Of String, Dictionary(Of String, KnowledgeDescription))
        Dim groups As New Dictionary(Of String, List(Of KnowledgeDescription))(StringComparer.Ordinal)

        For Each item As KnowledgeDescription In list
            Dim key As String = If(item.type, "")

            If Not groups.ContainsKey(key) Then
                groups(key) = New List(Of KnowledgeDescription)()
            End If
            groups(key).Add(item)
        Next

        Dim result As New Dictionary(Of String, Dictionary(Of String, KnowledgeDescription))(StringComparer.Ordinal)

        For Each item As KeyValuePair(Of String, List(Of KnowledgeDescription)) In groups
            Dim top As List(Of KnowledgeDescription) = TopNFactor(item.Value, 5)
            Dim byTarget As New Dictionary(Of String, KnowledgeDescription)(StringComparer.Ordinal)

            For Each description As KnowledgeDescription In top
                byTarget(description.target) = description
            Next

            result(item.Key) = byTarget
        Next

        Return result
    End Function

    Private Function TopNFactor(list As List(Of KnowledgeDescription),
                                n As Integer) As List(Of KnowledgeDescription)
        Dim byTarget As New Dictionary(Of String, List(Of KnowledgeDescription))(StringComparer.Ordinal)

        For Each item As KnowledgeDescription In list
            If Not byTarget.ContainsKey(item.target) Then
                byTarget(item.target) = New List(Of KnowledgeDescription)()
            End If
            byTarget(item.target).Add(item)
        Next

        Dim ordered As New List(Of KeyValuePair(Of String, List(Of KnowledgeDescription)))(byTarget)
        ordered.Sort(Function(a As KeyValuePair(Of String, List(Of KnowledgeDescription)),
                              b As KeyValuePair(Of String, List(Of KnowledgeDescription)))
                         Return SumScore(b.Value).CompareTo(SumScore(a.Value))
                     End Function)

        Dim result As New List(Of KnowledgeDescription)()
        Dim limit As Integer = Math.Min(n, ordered.Count)

        For i As Integer = 0 To limit - 1
            Dim best As KnowledgeDescription = Nothing

            For Each item As KnowledgeDescription In ordered(i).Value
                If best Is Nothing OrElse item.rawScore > best.rawScore Then
                    best = item
                End If
            Next

            If best IsNot Nothing Then result.Add(best)
        Next

        Return result
    End Function

    Private Function SumScore(list As List(Of KnowledgeDescription)) As Double
        Dim total As Double = 0.0
        For Each item As KnowledgeDescription In list
            total += item.rawScore
        Next
        Return total
    End Function

    Private Function Jaccard(x As Dictionary(Of String, KnowledgeDescription),
                             y As Dictionary(Of String, KnowledgeDescription)) As Double
        If x Is Nothing OrElse x.Count = 0 OrElse y Is Nothing OrElse y.Count = 0 Then
            Return 0.0
        End If

        ' Historical bug: the entity itself was inserted as if it were one of
        ' its own attributes, polluting both intersection and union.
        Try
            Dim queryKey As String = QueryOf(x)
            If Not x.ContainsKey(queryKey) Then x.Add(queryKey, BestOf(x))

            Dim targetKey As String = QueryOf(y)
            If Not y.ContainsKey(targetKey) Then y.Add(targetKey, BestOf(y))
        Catch ex As Exception
            ' Original code could throw here; keep the baseline running.
        End Try

        Dim intersect As New List(Of String)()
        For Each key As String In x.Keys
            If y.ContainsKey(key) Then intersect.Add(key)
        Next

        Dim intersectScore As Double = 0.0
        For Each key As String In intersect
            intersectScore += x(key).rawScore + y(key).rawScore
        Next

        Dim unionScore As Double = 0.0
        For Each item As KnowledgeDescription In x.Values
            unionScore += item.rawScore
        Next
        For Each item As KnowledgeDescription In y.Values
            unionScore += item.rawScore
        Next

        If unionScore <= 0.0 Then Return 0.0
        Return intersectScore / unionScore
    End Function

    Private Function QueryOf(x As Dictionary(Of String, KnowledgeDescription)) As String
        For Each item As KnowledgeDescription In x.Values
            Return item.query
        Next
        Return ""
    End Function

    Private Function BestOf(x As Dictionary(Of String, KnowledgeDescription)) As KnowledgeDescription
        Dim best As KnowledgeDescription = Nothing

        For Each item As KnowledgeDescription In x.Values
            If best Is Nothing OrElse item.rawScore > best.rawScore Then best = item
        Next
        Return best
    End Function

End Module
