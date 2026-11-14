Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports graphQL
Imports graphQL.Graph

''' <summary>One knowledge source file, its entity group and its origin.</summary>
Public Class SourceFile

    Public Property Path As String
    Public Property Group As String
    Public Property Source As String
    Public Property Entity As String

    Public Sub New(path As String, group As String, source As String)
        Me.Path = path
        Me.Group = group
        Me.Source = source
        Me.Entity = group & "@" & source
    End Sub

End Class

''' <summary>A pair with its ground-truth equivalence label.</summary>
Public Class LabeledPair

    Public Property X As String
    Public Property Y As String
    Public Property IsEquivalent As Boolean
    Public Property Group As String

    Public Overrides Function ToString() As String
        Return $"{X} <=> {Y} : {If(IsEquivalent, "positive", "negative")}"
    End Function

End Class

''' <summary>The built graph plus the automatically derived labelled pairs.</summary>
Public Class EvaluationDataSet

    Public Property KnowledgeBase As GraphPool
    Public Property Sources As New List(Of SourceFile)()
    Public Property Pairs As New List(Of LabeledPair)()

End Class

''' <summary>
''' Read-only loader for the CSV fixtures under test/knowledges.
''' </summary>
''' <remarks>
''' Each fixture is a ``key,value`` table describing one entity from one
''' database (KEGG / ChEBI / HMDB). Fixtures describing the same chemical
''' entity become positive pairs; fixtures from different entities become
''' negative pairs. Leucine and isoleucine are structural isomers sharing the
''' same formula, which makes them deliberately hard negatives.
''' </remarks>
Public Module EvaluationDataSetBuilder

    ''' <summary>Root folder containing the CSV fixtures.</summary>
    Public Function TestDataRoot() As String
        ' src/graphQL.Test/bin/Debug/net10.0 -> ../../../../.. == repository root
        Dim base As String = AppContext.BaseDirectory
        Dim current As New DirectoryInfo(base)

        For i As Integer = 1 To 6
            If current Is Nothing Then Exit For
            If Directory.Exists(System.IO.Path.Combine(current.FullName, "test", "knowledges")) Then
                Return System.IO.Path.Combine(current.FullName, "test", "knowledges")
            End If
            current = current.Parent
        Next

        ' Fallback for a known workspace layout.
        Return "G:\graphQL\test\knowledges"
    End Function

    Private Function SourceList(root As String) As List(Of SourceFile)
        Dim list As New List(Of SourceFile)()
        Dim p As Func(Of String, String) = Function(relative As String)
                                               Return System.IO.Path.Combine(root, relative)
                                           End Function

        list.Add(New SourceFile(p("water.csv"), "water", "kegg"))
        list.Add(New SourceFile(p("water_chebi.csv"), "water", "chebi"))

        list.Add(New SourceFile(p("kegg.csv"), "aspirin", "kegg"))
        list.Add(New SourceFile(p("chebi.csv"), "aspirin", "chebi"))
        list.Add(New SourceFile(p("hmdb.csv"), "aspirin", "hmdb"))

        list.Add(New SourceFile(p(System.IO.Path.Combine("leucine", "kegg.csv")), "leucine", "kegg"))
        list.Add(New SourceFile(p(System.IO.Path.Combine("leucine", "hmdb.csv")), "leucine", "hmdb"))

        list.Add(New SourceFile(p(System.IO.Path.Combine("isoleucine", "kegg.csv")), "isoleucine", "kegg"))
        list.Add(New SourceFile(p(System.IO.Path.Combine("isoleucine", "hmdb.csv")), "isoleucine", "hmdb"))

        Return list
    End Function

    ''' <summary>
    ''' Build the graph and derive every labelled pair automatically.
    ''' </summary>
    Public Function Build() As EvaluationDataSet
        Dim root As String = TestDataRoot()
        Dim sources As List(Of SourceFile) = SourceList(root)
        Dim kb As New GraphPool(New Knowledge() {}, New Association() {})
        Dim loaded As New List(Of SourceFile)()

        For Each item As SourceFile In sources
            If Not File.Exists(item.Path) Then
                Console.WriteLine($"  skip missing fixture: {item.Path}")
                Continue For
            End If

            Dim metadata As Dictionary(Of String, String()) = LoadMetadata(item.Path)
            Call kb.AddKnowledge(item.Entity, item.Source, metadata, False)
            loaded.Add(item)
        Next

        Dim data As New EvaluationDataSet With {
            .KnowledgeBase = kb,
            .Sources = loaded
        }

        For i As Integer = 0 To loaded.Count - 1
            For j As Integer = i + 1 To loaded.Count - 1
                Dim a As SourceFile = loaded(i)
                Dim b As SourceFile = loaded(j)
                Dim sameGroup As Boolean = String.Equals(a.Group, b.Group, StringComparison.OrdinalIgnoreCase)

                data.Pairs.Add(New LabeledPair With {
                    .X = a.Entity,
                    .Y = b.Entity,
                    .IsEquivalent = sameGroup,
                    .Group = If(sameGroup, a.Group, a.Group & "/" & b.Group)
                })
            Next
        Next

        Return data
    End Function

    ''' <summary>Parse a ``key,value`` fixture into field groups.</summary>
    Public Function LoadMetadata(path As String) As Dictionary(Of String, String())
        Dim result As New Dictionary(Of String, List(Of String))(StringComparer.OrdinalIgnoreCase)

        Using reader As New StreamReader(path, Encoding.UTF8, True)
            Dim line As String = reader.ReadLine()
            Dim isHeader As Boolean = True

            While line IsNot Nothing
                Dim fields As String() = ParseCsvLine(line)

                If isHeader Then
                    isHeader = False
                ElseIf fields.Length >= 2 Then
                    Dim key As String = fields(0).Trim()
                    Dim value As String = fields(1).Trim()

                    If key.Length > 0 AndAlso value.Length > 0 Then
                        If Not result.ContainsKey(key) Then
                            result(key) = New List(Of String)()
                        End If
                        result(key).Add(value)
                    End If
                End If

                line = reader.ReadLine()
            End While
        End Using

        Dim metadata As New Dictionary(Of String, String())(StringComparer.OrdinalIgnoreCase)

        For Each item As KeyValuePair(Of String, List(Of String)) In result
            metadata(item.Key) = item.Value.ToArray()
        Next

        Return metadata
    End Function

    ''' <summary>Minimal CSV line parser with support for quoted commas.</summary>
    Private Function ParseCsvLine(line As String) As String()
        If line Is Nothing Then Return New String() {}

        Dim fields As New List(Of String)()
        Dim buffer As New StringBuilder()
        Dim inQuotes As Boolean = False
        Dim i As Integer = 0

        While i < line.Length
            Dim ch As Char = line(i)

            If ch = """"c Then
                If inQuotes AndAlso i + 1 < line.Length AndAlso line(i + 1) = """"c Then
                    buffer.Append(""""c)
                    i += 1
                Else
                    inQuotes = Not inQuotes
                End If
            ElseIf ch = ","c AndAlso Not inQuotes Then
                fields.Add(buffer.ToString())
                buffer.Clear()
            Else
                buffer.Append(ch)
            End If

            i += 1
        End While

        fields.Add(buffer.ToString())
        Return fields.ToArray()
    End Function

End Module
