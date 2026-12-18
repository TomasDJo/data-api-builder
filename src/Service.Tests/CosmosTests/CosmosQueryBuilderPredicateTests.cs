// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Azure.DataApiBuilder.Core.Models;
using Azure.DataApiBuilder.Core.Resolvers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Azure.DataApiBuilder.Service.Tests.CosmosTests
{
    /// <summary>
    /// Pure tests for <see cref="CosmosQueryBuilder"/> predicate building (no Cosmos DB needed).
    /// </summary>
    [TestClass, TestCategory(TestCategory.COSMOSDBNOSQL)]
    public class CosmosQueryBuilderPredicateTests
    {
        private class TestCosmosQueryBuilder : CosmosQueryBuilder
        {
            public string BuildPredicate(Predicate predicate) => Build(predicate);
        }

        /// <summary>
        /// A flat filter: { or: [ {f: {eq: $v0}}, ... ] } becomes a right-nested chain of
        /// predicates. Building it must be linear in the chain length; resolving the right
        /// operand more than once per level made it exponential (30 elements never finished).
        /// </summary>
        [TestMethod, Timeout(5000)]
        public void Build_LongFlatOrChain_IsLinearAndCorrect()
        {
            const int count = 30;
            List<PredicateOperand> operands = Enumerable.Range(0, count)
                .Select(i => new PredicateOperand(new Predicate(
                    new PredicateOperand(new Column(tableSchema: string.Empty, tableName: "c", columnName: "f", tableAlias: "c")),
                    PredicateOperation.Equal,
                    new PredicateOperand($"@param{i}"))))
                .ToList();

            Predicate chain = GQLFilterParser.MakeChainPredicate(operands, PredicateOperation.OR);
            string actual = Regex.Replace(new TestCosmosQueryBuilder().BuildPredicate(chain), @"\s+", " ");

            string expected = "(" + string.Join(" OR ", Enumerable.Range(0, count).Select(i => $"c.f = @param{i}")) + " )";
            Assert.AreEqual(expected, actual);
        }

        /// <summary>
        /// Mixed and/or with IS NULL, case-insensitive, ARRAY_CONTAINS and plain operands:
        /// pins the SQL of every binary branch that shares the once-resolved operands.
        /// </summary>
        [TestMethod]
        public void Build_MixedPredicate_EmitsEveryBranch()
        {
            static PredicateOperand Col(string name) => new(new Column(tableSchema: string.Empty, tableName: "c", columnName: name, tableAlias: "c"));
            static PredicateOperand P(PredicateOperand l, PredicateOperation op, PredicateOperand r) => new(new Predicate(l, op, r));

            Predicate inner = GQLFilterParser.MakeChainPredicate(new List<PredicateOperand>
            {
                P(Col("b"), PredicateOperation.Equal, new PredicateOperand("@p0")),
                P(Col("c"), PredicateOperation.CI_CONTAINS, new PredicateOperand("@p1")),
                P(Col("d"), PredicateOperation.ARRAY_CONTAINS, new PredicateOperand("@p2")),
            }, PredicateOperation.OR);
            Predicate root = GQLFilterParser.MakeChainPredicate(new List<PredicateOperand>
            {
                P(Col("a"), PredicateOperation.IS, new PredicateOperand(GQLFilterParser.NullStringValue)),
                new(inner),
            }, PredicateOperation.AND);

            string actual = Regex.Replace(new TestCosmosQueryBuilder().BuildPredicate(root), @"\s+", " ");

            Assert.AreEqual("((NOT IS_DEFINED(c.a) OR IS_NULL(c.a)) AND (c.b = @p0 OR CONTAINS(c.c, @p1, true) OR ARRAY_CONTAINS ( c.d, @p2) ) )", actual);
        }

        /// <summary>
        /// GraphQL returns null for a missing property, so isNull must treat a missing property as null.
        /// The emitted SQL is parenthesised so it composes inside and/or/not.
        /// </summary>
        [DataTestMethod]
        [DataRow(PredicateOperation.IS, "(NOT IS_DEFINED(c.a) OR IS_NULL(c.a))", DisplayName = "isNull: true")]
        [DataRow(PredicateOperation.IS_NOT, "(IS_DEFINED(c.a) AND NOT IS_NULL(c.a))", DisplayName = "isNull: false")]
        public void Build_IsNull_TreatsMissingPropertyAsNull(PredicateOperation op, string expected)
        {
            static PredicateOperand Col(string name) => new(new Column(tableSchema: string.Empty, tableName: "c", columnName: name, tableAlias: "c"));
            Predicate isNull = new(Col("a"), op, new PredicateOperand(GQLFilterParser.NullStringValue));
            Predicate equal = new(Col("b"), PredicateOperation.Equal, new PredicateOperand("@p0"));
            Predicate or = GQLFilterParser.MakeChainPredicate(new List<PredicateOperand> { new(isNull), new(equal) }, PredicateOperation.OR);

            TestCosmosQueryBuilder builder = new();
            Assert.AreEqual(expected, builder.BuildPredicate(isNull));
            Assert.AreEqual($"({expected} OR c.b = @p0 )", Regex.Replace(builder.BuildPredicate(or), @"\s+", " "));
        }
    }
}
