Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Text
Imports System.Globalization

''' <summary>Scores of one labelled pair produced by both algorithms.</summary>
Public Class ScoreRow

    Public Property X As String
    Public Property Y As String
    Public Property IsEquivalent As Boolean
    Public Property Group As String
    Public Property Baseline As Double
    Public Property Optimized As Double

End Class

''' <summary>Confusion matrix and derived metrics at one threshold.</summary>
Public Class EvaluationMetrics

    Public Property Threshold As Double
    Public Property TP As Integer
    Public Property FP As Integer
    Public Property FN As Integer
    Public Property TN As Integer

    Public ReadOnly Property Precision As Double
        Get
            Dim denominator As Integer = TP + FP
            If denominator = 0 Then Return 0.0
            Return CDbl(TP) / CDbl(denominator)
        End Get
    End Property

    Public ReadOnly Property Recall As Double
        Get
            Dim denominator As Integer = TP + FN
            If denominator = 0 Then Return 0.0
            Return CDbl(TP) / CDbl(denominator)
        End Get
    End Property

    Public ReadOnly Property F1 As Double
        Get
            Dim p As Double = Precision
            Dim r As Double = Recall
            If p + r <= 0.0 Then Return 0.0
            Return 2.0 * p * r / (p + r)
        End Get
    End Property

    Public ReadOnly Property Accuracy As Double
        Get
            Dim total As Integer = TP + FP + FN + TN
            If total = 0 Then Return 0.0
            Return CDbl(TP + TN) / CDbl(total)
        End Get
    End Property

    Public Overrides Function ToString() As String
        Return $"threshold={Threshold.ToString("F2")}, P={Precision.ToString("F3")}, " &
               $"R={Recall.ToString("F3")}, F1={F1.ToString("F3")}, acc={Accuracy.ToString("F3")} " &
               $"(TP={TP}, FP={FP}, FN={FN}, TN={TN})"
    End Function

End Class

''' <summary>Threshold sweeping and report table generation.</summary>
Public Module Metrics

    ''' <summary>Evaluate one algorithm's scores at a fixed threshold.</summary>
    Public Function Evaluate(rows As List(Of ScoreRow), useOptimized As Boolean,
                             threshold As Double) As EvaluationMetrics
        Dim result As New EvaluationMetrics With {.Threshold = threshold}

        For Each row As ScoreRow In rows
            Dim score As Double = If(useOptimized, row.Optimized, row.Baseline)
            Dim predicted As Boolean = score >= threshold

            If predicted AndAlso row.IsEquivalent Then
                result.TP += 1
            ElseIf predicted AndAlso Not row.IsEquivalent Then
                result.FP += 1
            ElseIf Not predicted AndAlso row.IsEquivalent Then
                result.FN += 1
            Else
                result.TN += 1
            End If
        Next

        Return result
    End Function

    ''' <summary>Sweep thresholds and return every measurement.</summary>
    Public Function Sweep(rows As List(Of ScoreRow), useOptimized As Boolean,
                          Optional stepSize As Double = 0.05) As List(Of EvaluationMetrics)
        Dim result As New List(Of EvaluationMetrics)()

        For i As Integer = 1 To 19
            Dim threshold As Double = CDbl(i) * stepSize
            result.Add(Evaluate(rows, useOptimized, threshold))
        Next

        Return result
    End Function

    ''' <summary>Best F1 over a sweep; ties resolved by higher precision.</summary>
    Public Function Best(sweep As List(Of EvaluationMetrics)) As EvaluationMetrics
        Dim bestResult As EvaluationMetrics = Nothing

        For Each item As EvaluationMetrics In sweep
            If bestResult Is Nothing OrElse item.F1 > bestResult.F1 OrElse
               (item.F1 = bestResult.F1 AndAlso item.Precision > bestResult.Precision) Then
                bestResult = item
            End If
        Next

        Return bestResult
    End Function

    ''' <summary>CSV table of per-pair scores.</summary>
    Public Function PairCsv(rows As List(Of ScoreRow)) As String
        Dim text As New StringBuilder()
        text.AppendLine("query,target,label,group,baseline,optimized,improved")

        For Each row As ScoreRow In rows
            text.Append(Csv(row.X)).Append(",")
            text.Append(Csv(row.Y)).Append(",")
            text.Append(If(row.IsEquivalent, "1", "0")).Append(",")
            text.Append(Csv(row.Group)).Append(",")
            text.Append(row.Baseline.ToString("F6", CultureInfo.InvariantCulture)).Append(",")
            text.Append(row.Optimized.ToString("F6", CultureInfo.InvariantCulture)).Append(",")

            Dim improved As String
            If row.IsEquivalent Then
                improved = If(row.Optimized > row.Baseline, "1", "0")
            Else
                improved = If(row.Optimized < row.Baseline, "1", "0")
            End If

            text.AppendLine(improved)
        Next

        Return text.ToString()
    End Function

    ''' <summary>CSV table of a full threshold sweep comparison.</summary>
    Public Function SweepCsv(baseline As List(Of EvaluationMetrics),
                             optimized As List(Of EvaluationMetrics)) As String
        Dim text As New StringBuilder()
        text.AppendLine("threshold,baseline_P,baseline_R,baseline_F1,baseline_acc," &
                        "optimized_P,optimized_R,optimized_F1,optimized_acc")

        For i As Integer = 0 To Math.Min(baseline.Count, optimized.Count) - 1
            Dim a As EvaluationMetrics = baseline(i)
            Dim b As EvaluationMetrics = optimized(i)

            text.Append(a.Threshold.ToString("F2", CultureInfo.InvariantCulture)).Append(",")
            text.Append(F(a.Precision)).Append(",").Append(F(a.Recall)).Append(",")
            text.Append(F(a.F1)).Append(",").Append(F(a.Accuracy)).Append(",")
            text.Append(F(b.Precision)).Append(",").Append(F(b.Recall)).Append(",")
            text.Append(F(b.F1)).Append(",").AppendLine(F(b.Accuracy))
        Next

        Return text.ToString()
    End Function

    Private Function F(value As Double) As String
        Return value.ToString("F6", CultureInfo.InvariantCulture)
    End Function

    Private Function Csv(value As String) As String
        If value Is Nothing Then Return ""
        Return value.Replace("""", """""").Replace(",", ";")
    End Function

End Module
