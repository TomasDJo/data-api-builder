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
    }
}
