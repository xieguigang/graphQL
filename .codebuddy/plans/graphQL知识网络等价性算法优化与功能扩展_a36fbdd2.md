---
name: graphQL知识网络等价性算法优化与功能扩展
overview: 修复并重写 graphQL 主项目中缺陷明显的等价性/别名相似度算法，复用并抽象下沉到底层公共库（KnowledgeGraph / graph-netcore5 / NLP.NET / word2vec），新增别名组发现、稀有度加权多指标相似度、图结构分析与关系语义扩展四类功能，并用 test/knowledges 数据构造正负例、以 DebugAudit 输出优化前后 Precision/Recall 对比报告。
todos:
  - id: sink-similarity-math
    content: 用 [subagent:code-explorer] 核实底层 API，在 graph-netcore5 下沉集合加权相似度、IDF 索引与 ScoreMetric 派生
    status: completed
  - id: sink-nlp-semantic
    content: 在 NLP.NET 新增名称归一化与编辑距离，在 word2vec 新增可插拔语义相似度、模型加载与两词余弦
    status: completed
  - id: sink-kg-engine
    content: 在 KnowledgeGraph 新增 IBipartiteView 抽象、加权相似度引擎、显著性别名发现、网络分析与本体推断
    status: completed
    dependencies:
      - sink-similarity-math
  - id: adapt-main-project
    content: 用 [skill:lsp-code-analysis] 定位调用点，新增 GraphModel 适配器并重写 Similar、修复 Jaccard/Alignment/Hub/GroupMeltdown
    status: completed
    dependencies:
      - sink-kg-engine
      - sink-nlp-semantic
  - id: expose-analysis-api
    content: 在 graphR/Query.vb 追加相似度明细、别名组与网络分析导出入口，保持 isEquals 兼容
    status: completed
    dependencies:
      - adapt-main-project
  - id: build-eval-console
    content: 新建 console 测试项目，用 test/knowledges 构造正负例与原版算法基线副本
    status: completed
    dependencies:
      - adapt-main-project
  - id: run-eval-and-tune
    content: 以 DebugAudit 输出优化前后 P/R/F1 报告，阈值扫描调参并验证无回归
    status: completed
    dependencies:
      - build-eval-console
      - expose-analysis-api
---

## 用户要求

优化 `G:\graphQL\src\graphQL\graphQL.vbproj` 中基于知识网络的实体等价性（别名）判断准确度，并新增更多知识网络分析功能；新增算法代码须尽量抽象并下沉到底层公共代码库，便于后续算法项目复用。澄清结果：以现有测试数据构造正负例、输出优化前后对比报告；四项新增功能全部纳入范围。

## 产品概述

系统把知识表示为节点网络：实体对象节点与属性对象节点相连，通过两个实体共享属性的交集程度判断二者是否指向同一知识对象（例如「水」与「water」）。当前已能给出判断但效果不佳，需要更准确、可解释、可配置的判断结果，并扩展为一套完整的知识网络分析能力。

## 核心功能

- **等价性判断优化**：修正现有判断中污染比较集合、重复计数、截断长尾属性、权重未归一化、构造不对称等问题；综合共享属性数量、属性区分度、字段分组权重、名称线索与可选语义线索，输出统一的等价性评分与可解释的得分明细。
- **别名组与规范名**：从全量实体中发现候选等价对，经显著性评估与传递闭包形成别名组，给出组内置信度、建议规范名与语言。
- **稀有度加权与多指标融合**：区分常见属性与稀有属性的贡献，融合多种相似度指标，阈值与各指标权重均可配置；无外部语义模型时自动退化为纯网络结构判断。
- **网络结构分析**：社区分组、节点重要度、连通分区、高频枢纽属性识别，以及网络统计摘要与结果导出。
- **关系与语义扩展**：上下位关系推断、两跳关联推荐、名称归一化与可选语义相似度融合。
- **准确度验证**：用现有测试数据自动构造标注正负例，对优化前后做阈值扫描与准确率/召回率/F1 对比，以 console 测试程序输出可复现的测试报告。
- **兼容性**：保留现有对外查询入口的签名与行为契约，新能力以新增入口与可配置选项提供。

## 技术栈选择

沿用项目现有技术栈，不引入新框架或新 NuGet 包：VB.NET + .NET SDK 风格项目（`net10.0`），主项目 `graphQL.vbproj` 与 R# 接口层 `graphR`，依赖 `Core.vbproj`（含 `DebugAudit`）、`graph-netcore5.vbproj`、`KnowledgeGraph.vbproj`、`NLP.NET.vbproj`、`word2vec.vbproj`。已确认 `graphQL.vbproj:57-64` 已引用全部四个底层库，SDK 默认包含新增 `*.vb`，**无需修改 `graphQL.vbproj` 或新增引用**；仅新建 console 测试项目需加入 `graphQL.sln`。

关键依赖方向（已核实）：`KnowledgeGraph.vbproj` 仅引用 `graph-netcore5`/`Math.NET5`/`Core`；`word2vec.vbproj` 额外引用 `NLP.NET`；`graphQL.vbproj` 引用全部四者。因此**语义/名称能力不能作为具体类型出现在 KnowledgeGraph 中**，改为以委托（`Func(Of String, String, Double)`）注入，由主项目作为组合根装配，避免新增跨库引用与循环依赖。

## 实现方案

### 总体策略

采用「**复用优先 + 一层薄抽象 + 主项目只做适配编排**」：不重写底层已有的二部图模型与消歧框架，而是给 `KnowledgeGraph` 增加一个只读的二部图视图接口 `IBipartiteView`（加法式修改，非破坏），所有新增算法针对该接口编写；主项目把 `GraphModel` 适配成 `KnowledgeGraph` 实例并注入名称/语义委托。这样既满足「抽象下沉、跨项目复用」，又最大化复用现有 `SimilarityMetrics` / `StatisticalTest` / `EntityDisambiguator` / `OntologyInferer` 与 `graph-netcore5` 的 `CreateEdgeMatrix` / `Louvain.Builder.Load` / `PageRank` / `WeightedPageRank.Rank` / `IteratesSubNetworks` / `BipartiteMatching.CreateMatches`。

### 关键决策与权衡

1. **抽象接口 vs 平行新模型**：选择让现有 `KnowledgeGraph` 实现 `IBipartiteView`，而非另建一套字符串 ID 模型。理由：现有模型的双向邻接表、度数、共享属性、置换检验、并查集消歧均已验证可用；平行模型会造成重复实现与行为分叉（技术债）。代价：需对 `KnowledgeGraph.vb` 做加法式修改——增加 `AddEdge(..., Optional weight As Double = 1.0)` 重载与内部权重字典、`GetEdgeWeight`、属性类别与实体语言元数据，并 `Implements IBipartiteView`；所有既有签名保持兼容。
2. **修复方式**：`GraphPool.Similar(x, y, weights)` 保留签名并改为委托到新引擎；删除其有缺陷的私有 `Jaccard`（`GraphPool.vb:250-251` 向输入字典插入实体自身污染交集/并集、`unionScore` 重复计数交集）、`getVectorSet` 的 `topNFactor(i, 5)` 截断、未归一化的 `(w * scores).Sum`。`weights` 缺失键不再静默丢弃，改为归一化后按默认权重补齐。`GetKnowledgeData` 保持不动（`graphR` 的 `getKnowledge` 在用）。
3. **可配置融合**：`SimilarityOptions` 持有指标权重、字段分组权重、IDF 开关、等价阈值，以及可为 `Nothing` 的 `NameSimilarity` / `SemanticSimilarity` 委托；输出 `SimilarityDetail`（各指标分量、各字段得分、共享属性清单、总分、判定）。语义模型缺失时由 `NullSemanticSimilarity` 返回 0 并自动重分配权重，退化为纯结构判断。
4. **消歧剪枝**：现有 `EntityDisambiguator.Disambiguate()` 是 O(n²) 全对 + 每对 5000 次置换检验，大规模图上不可接受。新增 `SynonymDiscovery` 用「属性 → 实体」倒排索引只生成至少共享一个属性的候选对，先以廉价 Jaccard/AA 阈值过滤，再对幸存候选执行置换检验（迭代数可配、可关闭），最后并查集传递闭包；规范名在「度数最大」基础上叠加 `mentions`、来源数与语言先验，并复用 `KnowledgeTerm.CreateNiceTerm` 的既有打分思路。
5. **网络分析封装**：`NetworkAnalysis` 只做薄封装，将 `IBipartiteView` 转成 `NetworkGraph` 后调用 `graph-netcore5` 现成算法，避免在底层库重造社区/中心性实现；注意 `Builder.Load` 要求节点 ID 从 0 连续编号，`CreateNetwork.vb:139-153` 的 `CreateGraph` 已是现成桥梁。

### 性能与可靠性

- 现状：`GraphPool.Similar` 的 `GetKnowledgeData` 每次全边扫描 O(E)，成对全图比较为 O(n²·E)；`CreateKnowledge.GroupMeltdown` 的 `getSharedNodes` 也按邻接全量取交集。
- 新方案：一次性构建邻接/倒排索引 O(V+E) 并缓存；单次相似度 O(d_x + d_y + |shared|)；候选对生成上界 O(Σ_a deg(a)²)，实际远小于 n²；IDF 预计算一次 O(E)，空间 O(V+E)。
- 瓶颈与缓解：高频枢纽属性（如 name、常见 formula）会造成候选爆炸与区分度下降 → IDF 降权、跳过 `degree > cutoff` 的属性、设置 `maxCandidates` 上限；词向量按需加载并缓存、一次性 L2 归一化；置换检验提供近似/关闭开关。
- 边界：空集、单边、无共享属性、未知词条、权重和为 0、语义词表未命中、孤立子图均需返回确定的 0 值或安全结果，不抛异常、不产生 NaN。

### 避免技术债

底层库一律以新增文件 + 加法式重载为主；不修改 `SimilarityMetrics`、`EntityDisambiguator` 等既有 Public 行为；不改动 `graphR/Query.vb:203-210` 的 `isEquals` 签名，仅追加新导出；测试数据只读使用 `*.csv`，不触碰 `*.xls` 与 `man/` 文档。

## 实现注意事项

- 已验证 `DebugAudit` 位于 `Microsoft.VisualBasic.ApplicationServices.Debugging`（`Public Module`，Core.vbproj 内），可用 `Reset` / `Mark` / `Check` / `Require` / `AreEqual` / `V` / `Snapshot` / `Dump` / `ToJson` / `SaveReport(path)` / `FailureCount`；注意 `Check`/`Snapshot`/`Capture` 带 `<Conditional("DEBUG")>`，**测试程序必须用 Debug 配置编译**才能采集记录。报告写往 `test/algorithm_report/`（新建输出目录，非源码）。
- baseline 对比：在测试项目中保留一份**原版算法忠实副本** `LegacySimilarity.vb`，避免污染主项目；优化前后用同一份标注集与同一阈值扫描协议。
- 日志沿用现有 `Console.WriteLine` 进度风格（参考 `GraphActions.vb` 每 5% 打印），禁止逐 pair 打印；不把知识词条全文/数据源标识写入日志。
- 变更半径：`Similar(x, y, Optional weights)` 与 R `<ExportAPI("similarity")>` 契约不变（返回 0..1 `Double`）；`KnowledgeDescription.score`、`KnowledgeAlignment.getScoreXy` 的不对称构造、`HubAlignment` 原始计数矩阵、`CreateKnowledge.getSharedNodes` 的注释与实现不符一并修正，但不改变其对外调用形式。
- 复用 `NLP.NET` 的 `StemmerNormalize` 时需显式调用 `Stemmer.stem()`（现有扩展只做 `add` + `ToString`），不要直接依赖其输出结果。

## 架构设计

```mermaid
flowchart TB
  subgraph LOW["底层公共库：算法下沉，可跨项目复用"]
    G["graph-netcore5<br/>SetSimilarity / IdfIndex / ScoreMetric 派生<br/>复用 CreateEdgeMatrix, Louvain, PageRank, IteratesSubNetworks"]
    N["NLP.NET<br/>TermNormalizer / 编辑距离 / 模糊匹配"]
    W["word2vec<br/>ISemanticSimilarity / 模型加载 / 两词余弦"]
    K["KnowledgeGraph<br/>IBipartiteView + 加权相似度引擎 + SynonymDiscovery<br/>NetworkAnalysis / OntologyAndRecommend<br/>复用 SimilarityMetrics, StatisticalTest, EntityDisambiguator, OntologyInferer"]
  end
  subgraph MAIN["主项目 graphQL：适配与编排"]
    A["BipartiteViewAdapter<br/>GraphModel 转 KnowledgeGraph"]
    F["SemanticFusion<br/>归一化与语义委托装配"]
    S["KnowledgeSimilarity<br/>Similar / SimilarDetail / FindAliases"]
    R["KnowledgeNetworkReport<br/>统计摘要与导出"]
  end
  subgraph OUT["对外接口与验证"]
    API["graphR/Query.vb<br/>保留 isEquals，新增明细/别名组/分析入口"]
    T["graphQL.Test console<br/>DebugAudit 输出优化前后 P/R/F1 报告"]
  end
  G --> K
  G --> K
  K --> A
  N --> F
  W --> F
  A --> S
  F --> S
  A --> R
  K --> R
  S --> API
  R --> API
  S --> T
  R --> T
```

数据流：CSV 测试数据 / R 调用 → `GraphModel`（GraphPool 或 EvidenceGraph）→ `BipartiteViewAdapter`（`isMaster=True` 为实体、其余为属性，`Association.type` 为属性类别、`weight` 为边权）→ `KnowledgeGraph` 实现 `IBipartiteView` → 加权相似度引擎 / 显著性消歧 / 网络分析 → `SimilarityDetail`、`SynonymGroup`、分析报告 → R 导出或 `DebugAudit` 报告。

## 目录结构

### `G:\GCModeller\src\runtime\sciBASIC#\Data_science\Graph\`（graph-netcore5.vbproj）

```
Analysis/Similarity/
├── SetSimilarity.vb      # [NEW] 通用集合/向量相似度：Jaccard、加权 Jaccard、Overlap、Dice、Cosine、Inclusion、度数加权和；同时提供 ScoreMetric 派生类以复用 KNN 体系。纯数学、无业务依赖，供所有上层复用。
└── IdfIndex.vb           # [NEW] 二部图属性 IDF 索引：由「实体→属性集合」一次性构建，提供 Idf(attr)/Weight(attr) 与稀有度截断工具，支持属性度数 cutoff。
```

### `G:\GCModeller\src\runtime\sciBASIC#\nlp\NLP\`（NLP.NET.vbproj）

```
Text/
└── StringSimilarity.vb   # [NEW] 名称归一化与模糊匹配：TermNormalizer（组合 HuggingFace 的 Unicode NFKC/Lowercase/StripAccents Normalizer + 显式调用 Stemmer.stem）、Levenshtein 归一化相似度、JaroWinkler。补齐该库此前缺失的编辑距离能力。
```

### `G:\GCModeller\src\runtime\sciBASIC#\nlp\word2vec\`（word2vec.vbproj）

```
SemanticSimilarity.vb     # [NEW] 可插拔语义层：ISemanticSimilarity 接口、VectorModel 的实现（扩展方法提供两词余弦 CosineSimilarity、LoadModel/FromFile 文本向量加载、Save、一次性 L2 归一化）、NullSemanticSimilarity（IsAvailable=False，返回 0 触发退化）。以扩展方法实现，避免修改既有 VectorModel.vb。
```

### `G:\GCModeller\src\runtime\sciBASIC#\nlp\KnowledgeGraph\`（KnowledgeGraph.vbproj，核心下沉）

```
Abstractions/
└── IBipartiteView.vb     # [NEW] 只读二部图视图接口：EntityIds、GetEntityAttributes、GetSharedAttributes、GetEntityDegree/GetAttributeDegree、GetEdgeWeight、GetAttributeCategory、GetEntityName/GetEntityLanguage。所有新增算法只依赖此接口。
Similarity/
├── SimilarityOptions.vb  # [NEW] 配置项（指标权重、字段分组权重、UseIdf、EquivalenceThreshold、可为 Nothing 的名称/语义委托）与可解释结果 SimilarityDetail、别名发现选项。
└── BipartiteSimilarityEngine.vb # [NEW] 加权 Jaccard/余弦/Adamic-Adar/包含率 + IDF/稀有度加权 + 多指标融合，返回 SimilarityDetail；复用 graph-netcore5 的 SetSimilarity/IdfIndex。
Discovery/
└── SynonymDiscovery.vb   # [NEW] 倒排索引候选剪枝、复用 StatisticalTest 的置换检验、并查集传递闭包、Bonferroni 校正、置信度与规范名/语言推荐；对齐 EntityDisambiguator.Disambiguate 的输出语义但支持加权与大规模剪枝。
Analysis/
├── NetworkAnalysis.vb    # [NEW] 将 IBipartiteView 转 NetworkGraph 后封装社区发现、PageRank/加权 PageRank、介数中心性、连通分量、hub 属性识别与网络统计摘要；薄封装 graph-netcore5 现成 API。
└── OntologyAndRecommend.vb # [NEW] 基于包含率与 OntologyInferer 的 Is-A/上下位推断，以及「实体→共享属性→实体」两跳关联推荐（按 IDF 稀有度排序）。
KnowledgeGraph.vb         # [MODIFY] 加法式扩展：Implements IBipartiteView；新增 AddEdge 的 weight 可选重载与内部权重字典、GetEdgeWeight、属性 Category 与 Entity 语言/元数据访问器。既有 Public 签名与无权边行为保持不变。
```

### `G:\graphQL\src\graphQL\`（graphQL.vbproj，主项目：适配与编排）

```
Analysis/
├── BipartiteViewAdapter.vb   # [NEW] GraphModel→KnowledgeGraph 适配器：按 isMaster 区分实体/属性，映射 Association.type 为属性类别、weight 为边权，维护 id↔label 映射表并缓存一次索引，供 GraphPool 与 EvidenceGraph 共用。
├── SemanticFusion.vb         # [NEW] 组合根：用 NLP.NET TermNormalizer 与可选 word2vec 模型构造 NameSimilarity/SemanticSimilarity 委托；无模型时用 NullSemanticSimilarity 退化。
├── KnowledgeSimilarity.vb    # [NEW] 对外等价性门面：Similar(x,y,weights)、SimilarDetail(x,y,options)、FindAliases、EquivalentGroups、IsEquivalent，装配适配器与引擎。
└── KnowledgeNetworkReport.vb # [NEW] 网络统计摘要、别名组与关联推荐结果的整理与导出（表格/JSON），供 R 与测试程序复用。
Graph/
└── GraphPool.vb          # [MODIFY] 重写 Similar：委托到知识相似度引擎；移除有缺陷的私有 Jaccard/getVectorSet/topNFactor，修复权重归一化与缺失键处理；保留 GetKnowledgeData 与 AddKnowledge 不变。
KnowledgeDescription.vb   # [MODIFY] 拆分 confidence（归一化的边权/置信度）与 score 的语义，避免把原始计数与 is 关系的 10 倍放大直接当相似度分量。
KnowledgeBuilder/
├── KnowledgeAlignment.vb # [MODIFY] getScoreXy 改为对称构造，引入字段分组权重与 IDF，向量构造后复用底层加权度量而非等权 SSM。
├── HubAlignment.vb       # [MODIFY] 共享矩阵值由原始计数改为 0..1 归一化相似度，避免计数尺度影响 BTreeCluster 阈值。
├── CreateKnowledge.vb    # [MODIFY] getSharedNodes 改为度数归一化且按属性稀有度加权的共享得分（修正与 XML 注释不符）；GroupMeltdown 的分位数阈值与聚类改基于归一化得分。
KnowledgeTerm.vb          # [MODIFY] 规范名选择复用新的 SynonymDiscovery/规范名评分，替换偏向短名的 6/nc 启发式。
graphQL.vbproj            # 无需修改：SDK 默认包含新增 *.vb，且已引用全部四个底层库（第 57-64 行）。
```

### `G:\graphQL\src\graphR\`

```
Query.vb                  # [MODIFY] 保留 <ExportAPI("similarity")> isEquals 及其调用 kb.Similar 的行为；追加相似度明细、别名组/规范名、网络分析摘要与关联推荐等新导出，遵循现有 R# list/dataframe 转换约定。
```

### `G:\graphQL\src\graphQL.Test\`（新建 console 测试项目，按用户规则使用 DebugAudit）

```
graphQL.Test.vbproj       # [NEW] OutputType=Exe、net10.0；ProjectReference 指向 graphQL.vbproj 与 Core.vbproj（DebugAudit）。
Program.vb                # [NEW] 入口：Reset→构建图→跑 baseline 与优化版→阈值扫描→DebugAudit.Check/Require/AreEqual/Mark 记录→Dump 与 SaveReport 输出到 test/algorithm_report/；以 FailureCount 决定退出码。必须 Debug 配置编译。
EvaluationDataSet.vb      # [NEW] 只读解析 test/knowledges 下 water.csv、water_chebi.csv、chebi.csv、hmdb.csv、kegg.csv 等 key,value 数据，构建 GraphPool 并自动标注等价正例（同一实体跨来源/别名）与非等价负例。
LegacySimilarity.vb       # [NEW] 原版 GraphPool.Similar/Jaccard 算法的忠实副本，仅用于 A/B 基线，不参与生产代码。
Metrics.vb                # [NEW] Precision/Recall/F1、阈值扫描与样例明细表生成。
```

另有 `G:\graphQL\src\graphQL.sln` **[MODIFY]** 加入新测试项目；`G:\graphQL\test\knowledges\*.csv` 为只读输入，`G:\graphQL\test\algorithm_report\` 为运行时生成的报告目录。

## 关键代码结构（新增接口契约，仅接口级定义）

```
' KnowledgeGraph.vbproj：所有新增算法依赖的抽象视图
Public Interface IBipartiteView
    ReadOnly Property EntityIds As IEnumerable(Of Integer)
    Function GetEntityAttributes(entityId As Integer) As HashSet(Of Integer)
    Function GetSharedAttributes(a As Integer, b As Integer) As HashSet(Of Integer)
    Function GetEntityDegree(entityId As Integer) As Integer
    Function GetAttributeDegree(attrId As Integer) As Integer
    Function GetEdgeWeight(entityId As Integer, attrId As Integer) As Double
    Function GetAttributeCategory(attrId As Integer) As String
    Function GetEntityName(entityId As Integer) As String
    Function GetEntityLanguage(entityId As Integer) As String
End Interface
```

```
' KnowledgeGraph.vbproj：可配置相似度与可解释结果
Public Class SimilarityOptions
    Public Property MetricWeights As Dictionary(Of String, Double)      ' jaccard/cosine/adamicadar/inclusion/name/semantic
    Public Property CategoryWeights As Dictionary(Of String, Double)    ' 字段分组权重，缺失键按默认权重
    Public Property UseIdf As Boolean
    Public Property EquivalenceThreshold As Double
    Public Property NameSimilarity As Func(Of String, String, Double)     ' 可为 Nothing
    Public Property SemanticSimilarity As Func(Of String, String, Double) ' 可为 Nothing
End Class

Public Class SimilarityDetail
    Public Property Query As String
    Public Property Target As String
    Public Property Metrics As Dictionary(Of String, Double)
    Public Property CategoryScores As Dictionary(Of String, Double)
    Public Property SharedAttributes As String()
    Public Property Score As Double
    Public Property IsEquivalent As Boolean
End Class
```

```
' word2vec.vbproj：可插拔语义相似度（无模型时退化）
Public Interface ISemanticSimilarity
    ReadOnly Property IsAvailable As Boolean
    Function Similarity(termA As String, termB As String) As Double
    Function GetVector(term As String) As Single()
End Interface
```

## Agent Extensions

### SubAgent

- **code-explorer**
- Purpose: 在动手修改前，跨 `graph-netcore5`、`KnowledgeGraph`、`NLP.NET`、`word2vec` 四个项目核实既有类型/方法签名、命名空间与调用点，确认 `ScoreMetric`、`Utils.CreateEdgeMatrix`、`StatisticalTest`、`INormalizer`、`VectorModel` 的准确契约及 `DebugAudit` 报告 API。
- Expected outcome: 产出经路径与行号佐证的 API 清单与冲突/循环依赖风险清单，确保下沉的新文件命名、命名空间与重载不破坏既有编译与引用关系。

### Skill

- **lsp-code-analysis**
- Purpose: 对 `GraphPool.Similar`、`KnowledgeAlignment.GetSimilarity`、`HubAlignment.GetSimilarity`、`CreateKnowledge.getSharedNodes`、`graphR.Query.isEquals` 做定义/引用与影响范围分析。
- Expected outcome: 得到完整调用点清单与影响半径报告，验证重写与归一化改动不遗漏 R# 导出、聚类与知识抽取链路，保证向后兼容。