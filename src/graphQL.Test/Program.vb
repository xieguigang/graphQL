Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports graphQL
Imports graphQL.Graph
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.Data.NLP.Knowledge

''' <summary>
''' Console evaluation harness. Records every assertion and the final A/B
''' comparison through DebugAudit and writes reproducible reports.
''' </summary>
''' <remarks>
''' Build and run with the Debug configuration: DebugAudit.Check / Snapshot /
''' Capture are marked &lt;Conditional("DEBUG")&gt; and would be stripped in
''' Release. Test / Require / Mark / Dump / SaveReport always run.
''' </remarks>
Public Module Program

    ''' <summary>Algorithm comparison entry point.</summary>
    Public Function Main() As Integer
        Call DebugAudit.Reset()
        DebugAudit.ThrowOnFailure = False
        DebugAudit.MaxEvents = 4096

        Dim reportRoot As String = TestReportRoot()
        If Not Directory.Exists(reportRoot) Then
            Call Directory.CreateDirectory(reportRoot)
        End If

        Try
            Return Run(reportRoot)
        Catch ex As Exception
            Call DebugAudit.Mark("fatal_exception", ex.ToString())
            Call DebugAudit.Test(False, $"unexpected failure: {ex.Message}")
            Call WriteReports(reportRoot, New List(Of ScoreRow)(),
                              New List(Of EvaluationMetrics)(),
                              New List(Of EvaluationMetrics)(), Nothing, Nothing)
            Console.WriteLine(DebugAudit.Dump())
            Console.WriteLine(ex.ToString())
            Call DebugAudit.SaveReport(System.IO.Path.Combine(reportRoot, "debug_audit.json"))
            Return 2
        End Try
    End Function

    Private Function Run(reportRoot As String) As Integer
        ' --------------------------------------------------------------
        ' 1. dataset
        ' --------------------------------------------------------------
        Dim data As EvaluationDataSet = EvaluationDataSetBuilder.Build()

        Call DebugAudit.Mark("evaluation.start", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
        Call DebugAudit.Mark("dataset.sources", data.Sources.Count)
        Call DebugAudit.Mark("dataset.pairs", data.Pairs.Count)
        Call DebugAudit.Check(data.Sources.Count >= 6, "至少加载 6 个知识来源文件")
        Call DebugAudit.Test(data.Pairs.Count > 0, "自动标注产生了实体对")

        Dim positives As Integer = 0
        For Each pair As LabeledPair In data.Pairs
            If pair.IsEquivalent Then positives += 1
        Next
        Call DebugAudit.Mark("dataset.positives", positives)
        Call DebugAudit.Mark("dataset.negatives", data.Pairs.Count - positives)
        Call DebugAudit.Test(positives > 0 AndAlso positives < data.Pairs.Count,
                             "标注集同时包含正例与负例")

        ' --------------------------------------------------------------
        ' 2. score every pair with both algorithms
        ' --------------------------------------------------------------
        Dim rows As New List(Of ScoreRow)()

        For Each pair As LabeledPair In data.Pairs
            Dim baseline As Double = LegacySimilarity.Similar(data.KnowledgeBase, pair.X, pair.Y)
            ' Use the real production entry point, not the facade directly.
            Dim optimized As Double = data.KnowledgeBase.Similar(pair.X, pair.Y)

            rows.Add(New ScoreRow With {
                .X = pair.X,
                .Y = pair.Y,
                .IsEquivalent = pair.IsEquivalent,
                .Group = pair.Group,
                .Baseline = baseline,
                .Optimized = optimized
            })
        Next

        Dim allFinite As Boolean = True
        Dim allBounded As Boolean = True

        For Each row As ScoreRow In rows
            If Double.IsNaN(row.Optimized) OrElse Double.IsInfinity(row.Optimized) Then
                allFinite = False
            End If
            If row.Optimized < 0.0 OrElse row.Optimized > 1.0 Then
                allBounded = False
            End If
        Next

        Call DebugAudit.Test(allFinite, "优化算法不产生 NaN / Infinity")
        Call DebugAudit.Test(allBounded, "优化算法得分全部落在 [0,1]")

        ' --------------------------------------------------------------
        ' 3. optional configuration paths must degrade gracefully
        ' --------------------------------------------------------------
        Dim sample As LabeledPair = data.Pairs(0)
        Dim fieldWeights As New Dictionary(Of String, Double) From {
            {"formula", 3.0},
            {"cas", 2.0},
            {"name", 1.0}
        }

        Dim weighted As Double = data.KnowledgeBase.Similar(sample.X, sample.Y, fieldWeights)
        Dim noModel As Double = KnowledgeSimilarity.Similar(data.KnowledgeBase, sample.X, sample.Y,
                                                           Nothing, "does-not-exist.vec")

        Call DebugAudit.Test(weighted >= 0.0 AndAlso weighted <= 1.0,
                             "字段权重配置下得分仍然有界")
        Call DebugAudit.Test(noModel >= 0.0 AndAlso noModel <= 1.0,
                             "缺少词向量模型时自动退化为纯图结构")
        Call DebugAudit.Check(Not Double.IsNaN(noModel), "退化路径不返回 NaN")

        ' --------------------------------------------------------------
        ' 4. new knowledge-network analysis features (smoke tests)
        ' --------------------------------------------------------------
        Dim analysis As NetworkAnalysisResult = KnowledgeSimilarity.AnalyzeNetwork(data.KnowledgeBase, 10, 50)
        Dim groups As List(Of AliasGroup) = KnowledgeSimilarity.EquivalentGroups(data.KnowledgeBase, 0.20)
        Dim ontology As List(Of OntologyLink) = KnowledgeSimilarity.InferOntology(data.KnowledgeBase)
        Dim recommendations As List(Of RecommendedLink) =
            KnowledgeSimilarity.Recommend(data.KnowledgeBase, "water@kegg", 5)
        Dim detail As SimilarityDetail =
            KnowledgeSimilarity.SimilarDetail(data.KnowledgeBase, "water@kegg", "water@chebi")
        Dim report As KnowledgeNetworkReport = KnowledgeNetworkReportBuilder.Build(data.KnowledgeBase, 10, 50)

        Call DebugAudit.Mark("analysis.entities", analysis.Summary.EntityCount)
        Call DebugAudit.Mark("analysis.attributes", analysis.Summary.AttributeCount)
        Call DebugAudit.Mark("analysis.edges", analysis.Summary.EdgeCount)
        Call DebugAudit.Mark("analysis.communities", analysis.Summary.CommunityCount)
        Call DebugAudit.Mark("analysis.components", analysis.Summary.ComponentCount)
        Call DebugAudit.Mark("alias.groups", groups.Count)
        Call DebugAudit.Mark("ontology.links", ontology.Count)
        Call DebugAudit.Mark("recommendations", recommendations.Count)

        Call DebugAudit.Test(analysis.Summary.EntityCount = data.Sources.Count,
                             "网络统计覆盖全部实体节点")
        Call DebugAudit.Test(analysis.Summary.EdgeCount > 0, "网络统计统计到边")
        Call DebugAudit.Test(analysis.Nodes.Count = data.Sources.Count,
                             "每个实体都有 PageRank / 介数 / 社区得分")
        Call DebugAudit.Test(groups.Count >= 4,
                             "标定后的默认阈值发现全部 4 个真实实体的别名组")
        Call DebugAudit.Test(detail.IsEquivalent,
                             "默认阈值下 water@kegg 与 water@chebi 被判定为等价")
        Call DebugAudit.Test(KnowledgeSimilarity.IsEquivalent(data.KnowledgeBase, "water@kegg", "water@chebi"),
                             "布尔等价入口与可解释明细的判定一致")
        Call DebugAudit.Test(detail.Score > 0.0, "水的跨源等价对得到非零得分")
        Call DebugAudit.Test(detail.CommonNeighbors > 0, "水的跨源等价对存在共享属性")
        Call DebugAudit.Test(report.ToJson().Length > 100, "分析报告可以序列化为 JSON")
        Call DebugAudit.Test(analysis.ToCsv().Length > 50, "网络分析结果可以导出 CSV")

        ' Hard negatives: leucine and isoleucine are structural isomers sharing
        ' the same molecular formula, but they are different entities.
        Dim hardNegativeScore As Double = data.KnowledgeBase.Similar("leucine@kegg", "isoleucine@kegg")
        Call DebugAudit.Mark("hard_negative.isomers", hardNegativeScore)
        Call DebugAudit.Test(hardNegativeScore < 0.20,
                             "同分异构体（leucine / isoleucine）不应被判定为等价")

        ' --------------------------------------------------------------
        ' 5. threshold sweep and A/B comparison
        ' --------------------------------------------------------------
        Dim baselineSweep As List(Of EvaluationMetrics) = Metrics.Sweep(rows, False)
        Dim optimizedSweep As List(Of EvaluationMetrics) = Metrics.Sweep(rows, True)
        Dim baselineBest As EvaluationMetrics = Metrics.Best(baselineSweep)
        Dim optimizedBest As EvaluationMetrics = Metrics.Best(optimizedSweep)

        Call DebugAudit.Snapshot(
            DebugAudit.V(positives),
            DebugAudit.V(baselineBest.F1),
            DebugAudit.V(optimizedBest.F1),
            DebugAudit.V(hardNegativeScore))

        Call DebugAudit.Mark("baseline.best", baselineBest.ToString())
        Call DebugAudit.Mark("optimized.best", optimizedBest.ToString())
        Call DebugAudit.Test(optimizedBest.F1 >= baselineBest.F1,
                             $"优化后最佳 F1 ({optimizedBest.F1:F3}) 不低于基线 ({baselineBest.F1:F3})")
        Call DebugAudit.Test(optimizedBest.Accuracy >= baselineBest.Accuracy,
                             "优化后最佳准确率不低于基线")

        ' The calibrated production default must also sit in the separation gap.
        Dim defaultMetrics As EvaluationMetrics = Metrics.Evaluate(rows, True, 0.20)
        Call DebugAudit.Mark("optimized.at_default_threshold", defaultMetrics.ToString())
        Call DebugAudit.Test(defaultMetrics.F1 >= 0.99,
                             "标定后的默认阈值 0.20 达到 F1=1.0")

        Call DebugAudit.Check(optimizedBest.TP + optimizedBest.FN = positives,
                              "正例数量在混淆矩阵中保持一致")

        Try
            Call DebugAudit.Require(rows.Count = data.Pairs.Count,
                                    "每一对标注样本都被评分")
        Catch ex As Exception
            Call DebugAudit.Test(False, $"Require 失败: {ex.Message}")
        End Try

        ' --------------------------------------------------------------
        ' 6. reports
        ' --------------------------------------------------------------
        ' Full network analysis report (JSON + per-node CSV).
        Call report.Save(System.IO.Path.Combine(reportRoot, "network_report.json"))
        Call WriteReports(reportRoot, rows, baselineSweep, optimizedSweep,
                          baselineBest, optimizedBest)

        Console.WriteLine(New String("="c, 68))
        Console.WriteLine("  graphQL equivalence algorithm A/B evaluation")
        Console.WriteLine(New String("="c, 68))
        Console.WriteLine($"  pairs       : {data.Pairs.Count} ({positives} positive / {data.Pairs.Count - positives} negative)")
        Console.WriteLine($"  baseline    : {baselineBest}")
        Console.WriteLine($"  optimized   : {optimizedBest}")
        Console.WriteLine($"  hard neg.   : leucine / isoleucine = {hardNegativeScore:F4}")
        Console.WriteLine($"  reports     : {reportRoot}")
        Console.WriteLine(New String("="c, 68))
        Console.WriteLine(DebugAudit.Dump())

        Return If(OwnFailureCount() = 0, 0, 2)
    End Function

    Private Sub WriteReports(reportRoot As String,
                             rows As List(Of ScoreRow),
                             baseline As List(Of EvaluationMetrics),
                             optimized As List(Of EvaluationMetrics),
                             baselineBest As EvaluationMetrics,
                             optimizedBest As EvaluationMetrics)
        If Not Directory.Exists(reportRoot) Then
            Call Directory.CreateDirectory(reportRoot)
        End If

        ' Primary report: DebugAudit JSON (records, captures, failureCount).
        Call DebugAudit.SaveReport(System.IO.Path.Combine(reportRoot, "debug_audit.json"))

        Dim summary As New StringBuilder()
        summary.AppendLine("graphQL knowledge network equivalence evaluation")
        summary.AppendLine($"generated : {DateTime.Now:yyyy-MM-dd HH:mm:ss}")
        summary.AppendLine($"pairs     : {rows.Count}")
        If baselineBest IsNot Nothing Then
            summary.AppendLine($"baseline  : {baselineBest}")
        End If
        If optimizedBest IsNot Nothing Then
            summary.AppendLine($"optimized : {optimizedBest}")
        End If
        summary.AppendLine($"evaluation failures : {OwnFailureCount()}")
        summary.AppendLine($"DebugAudit failures : {DebugAudit.FailureCount}")
        summary.AppendLine("note: the shared runtime emits benign 'target source sequence is nothing' " &
                           "startup assertions (App.vb:528, CliArgumentParsers.vb:135) into " &
                           "DebugAudit; they are excluded from evaluation failures but kept in " &
                           "debug_audit.json for transparency.")
        summary.AppendLine()
        summary.AppendLine("files: pairs.csv, sweep.csv, debug_audit.json, network_report.json, " &
                           "network_report.csv, debug_audit.txt")
        summary.AppendLine()
        summary.AppendLine(DebugAudit.Dump())

        Call File.WriteAllText(System.IO.Path.Combine(reportRoot, "README.txt"),
                               summary.ToString(), Encoding.UTF8)
        Call File.WriteAllText(System.IO.Path.Combine(reportRoot, "debug_audit.txt"),
                               DebugAudit.Dump(), Encoding.UTF8)
        Call File.WriteAllText(System.IO.Path.Combine(reportRoot, "pairs.csv"),
                               Metrics.PairCsv(rows), Encoding.UTF8)
        Call File.WriteAllText(System.IO.Path.Combine(reportRoot, "sweep.csv"),
                               Metrics.SweepCsv(baseline, optimized), Encoding.UTF8)
    End Sub

    ''' <summary>
    ''' Count only failures produced by this evaluation. On first use the shared
    ''' runtime logs benign "target source sequence ... is nothing" assertions
    ''' (e.g. App.vb:528 and CliArgumentParsers.vb:135) into DebugAudit during
    ''' static initialization. Those records stay in the JSON report for
    ''' transparency but are excluded from the harness exit code.
    ''' </summary>
    Private Function OwnFailureCount() As Integer
        Dim count As Integer = 0

        For Each record As DebugAuditEvent In DebugAudit.Records
            If record.Succeeded Then Continue For

            Dim fromRuntime As Boolean = record.SourceFile IsNot Nothing AndAlso
                record.SourceFile.IndexOf("graphQL.Test", StringComparison.OrdinalIgnoreCase) < 0
            Dim isStartupWarning As Boolean = record.Message IsNot Nothing AndAlso
                record.Message.StartsWith("target source sequence", StringComparison.OrdinalIgnoreCase)

            If fromRuntime AndAlso isStartupWarning Then Continue For

            count += 1
        Next

        Return count
    End Function

    Private Function TestReportRoot() As String
        Dim knowledges As String = EvaluationDataSetBuilder.TestDataRoot()
        Dim parent As DirectoryInfo = Directory.GetParent(knowledges)
        Dim testRoot As String = If(parent Is Nothing, knowledges, parent.FullName)

        Return System.IO.Path.Combine(testRoot, "algorithm_report")
    End Function

End Module
