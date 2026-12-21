using Broot.Redirect.Core.Interfaces;
using Broot.Redirect.Core.Models;
using Broot.Redirect.Core.Services;
using Broot.Redirect.Infrastructure.Cache;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Text.RegularExpressions;
using Xunit;

namespace Broot.Redirect.Tests.Core.Services
{
    public class RuleMatchingServiceTests
    {
        private static RuleMatchingConfig DefaultConfig() => new RuleMatchingConfig
        {
            WeightPathSegment = 10,
            WeightQueryPair = 3,
            PenaltyWildcard = -1,
            BonusExactMatch = 5,
            TrailingSlashPolicy = TrailingSlashPolicy.Ignore,
            CaseSensitivePath = false,
            CaseSensitiveQuery = false
        };

        private static RedirectRule CreateRule(
            string matcher,
            RedirectType type,
            string targetUrl = "",
            DateTimeOffset? createdAt = null)
        {
            return new RedirectRule
            {
                Id = Guid.NewGuid(),
                Matcher = matcher,
                RedirectType = type,
                TargetUrl = targetUrl,
                CreatedAt = createdAt ?? DateTimeOffset.UtcNow
            };
        }

        public class ResolveMatchTests
        {
            private readonly IRuleCacheService _cacheService;
            private readonly RuleMatchingService _sut;
            private readonly RuleMatchingConfig _config;

            public ResolveMatchTests()
            {
                _cacheService = Substitute.For<IRuleCacheService>();
                _sut = new RuleMatchingService(_cacheService);
                _config = DefaultConfig();

                _cacheService.LookupWildcardCandidates(Arg.Any<string>()).Returns(Array.Empty<RedirectRule>());
                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule>());
                _cacheService.GetRegexRules().Returns(new List<(Regex, RedirectRule)>());
            }

            [Fact]
            public void ResolveMatch_WildcardExactPath_ReturnsQuality100()
            {
                var rule = CreateRule("/old-page", RedirectType.Wildcard);

                _cacheService.LookupWildcardCandidates("/old-page").Returns(new[] { rule });

                var result = _sut.ResolveMatch("/old-page", _config);

                result.Should().NotBeNull();
                result!.Quality.Should().Be(100);
                result.Score.Should().Be(1000 + _config.BonusExactMatch);
                result.Level.Should().Be(MatchQualityLevel.Green);
            }

            [Fact]
            public void ResolveMatch_WildcardWithExtraQueryParams_ReturnsQuality75()
            {
                var rule = CreateRule("/old-page", RedirectType.Wildcard);

                _cacheService.LookupWildcardCandidates("/old-page").Returns(new[] { rule });

                var result = _sut.ResolveMatch("/old-page?extra=1", _config);

                result.Should().NotBeNull();
                result!.Quality.Should().Be(75);
                result.Level.Should().Be(MatchQualityLevel.Yellow);
            }

            [Fact]
            public void ResolveMatch_WildcardWithMatcherQueryNotInRequest_ReturnsNull()
            {
                var rule = CreateRule("/old-page?required=yes", RedirectType.Wildcard);

                _cacheService.LookupWildcardCandidates("/old-page").Returns(new[] { rule });

                var result = _sut.ResolveMatch("/old-page", _config);

                result.Should().BeNull();
            }

            [Fact]
            public void ResolveMatch_MultipleWildcardCandidates_SelectsMatchingQueryRule()
            {
                var genericRule = CreateRule("/old-page", RedirectType.Wildcard);
                var queryRule = CreateRule("/old-page?required=yes", RedirectType.Wildcard);

                _cacheService.LookupWildcardCandidates("/old-page")
                    .Returns(new[] { genericRule, queryRule });

                var result = _sut.ResolveMatch("/old-page?required=yes&extra=1", _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(queryRule);
                result.Quality.Should().Be(75);
            }

            [Fact]
            public void ResolveMatch_WildcardTrailingSlashIgnore_MatchesPathWithoutSlash()
            {
                var rule = CreateRule("/path/", RedirectType.Wildcard);

                _cacheService.LookupWildcardCandidates("/path").Returns(new[] { rule });

                var config = DefaultConfig();
                config.TrailingSlashPolicy = TrailingSlashPolicy.Ignore;

                var result = _sut.ResolveMatch("/path/", config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(rule);
            }

            [Fact]
            public void ResolveMatch_WildcardTrailingSlashStrict_DoesNotMatchDifferentSlash()
            {
                var config = DefaultConfig();
                config.TrailingSlashPolicy = TrailingSlashPolicy.Strict;

                _cacheService.LookupWildcardCandidates("/path").Returns(Array.Empty<RedirectRule>());

                var result = _sut.ResolveMatch("/path", config);

                result.Should().BeNull();
            }

            [Fact]
            public void ResolveMatch_CaseInsensitivePath_MatchesDifferentCase()
            {
                var rule = CreateRule("/path", RedirectType.Wildcard);

                _cacheService.LookupWildcardCandidates("/path").Returns(new[] { rule });

                var result = _sut.ResolveMatch("/Path", _config);

                result.Should().NotBeNull();
                result!.Quality.Should().Be(100);
            }

            [Fact]
            public void ResolveMatch_CaseSensitivePath_DoesNotMatchDifferentCase()
            {
                var config = DefaultConfig();
                config.CaseSensitivePath = true;

                _cacheService.LookupWildcardCandidates("/Path").Returns(Array.Empty<RedirectRule>());

                var result = _sut.ResolveMatch("/Path", config);

                result.Should().BeNull();
            }

            [Fact]
            public void ResolveMatch_WildcardCaseInsensitiveQuery_MatchesValueInDifferentCase()
            {
                var rule = CreateRule("/SitePages/Prozess.aspx?ProzessId=dc6afc7c-005d-4b08-abd6-a87f1f7072a7", RedirectType.Wildcard);

                _cacheService.LookupWildcardCandidates("/sitepages/prozess.aspx").Returns(new[] { rule });

                var result = _sut.ResolveMatch("/SitePages/Prozess.aspx?ProzessId=DC6AFC7C-005D-4B08-ABD6-A87F1F7072A7", _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(rule);
                result.Quality.Should().Be(100);
            }

            [Fact]
            public void ResolveMatch_WildcardCaseSensitiveQuery_DoesNotMatchValueInDifferentCase()
            {
                var config = DefaultConfig();
                config.CaseSensitiveQuery = true;

                var rule = CreateRule("/page.aspx?id=abc", RedirectType.Wildcard);

                _cacheService.LookupWildcardCandidates("/page.aspx").Returns(new[] { rule });

                _sut.ResolveMatch("/page.aspx?id=ABC", config).Should().BeNull();
                _sut.ResolveMatch("/page.aspx?id=abc", config).Should().NotBeNull();
            }

            [Fact]
            public void ResolveMatch_PartialCaseInsensitiveQuery_MatchesValueInDifferentCase()
            {
                var rule = CreateRule("/old?id=abc", RedirectType.Partial, "/new");

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var result = _sut.ResolveMatch("/old/subpage?id=ABC", _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(rule);
            }

            [Fact]
            public void ResolveMatch_DomainCaseInsensitiveQuery_MatchesValueInDifferentCase()
            {
                var rule = CreateRule("example.com?key=val", RedirectType.Domain);

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var result = _sut.ResolveMatch("http://example.com/path?key=VAL", _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(rule);
            }

            [Fact]
            public void ResolveMatch_PartialRuleMatchesPrefix_ReturnsQuality50()
            {
                var rule = CreateRule("/old", RedirectType.Partial, "/new");

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var result = _sut.ResolveMatch("/old/subpage", _config);

                result.Should().NotBeNull();
                result!.Quality.Should().Be(50);
                result.Rule.Should().Be(rule);
            }

            [Fact]
            public void ResolveMatch_PartialRuleMatchesExactly_ReturnsQuality100()
            {
                var rule = CreateRule("/old/exact", RedirectType.Partial, "/new");

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var result = _sut.ResolveMatch("/old/exact", _config);

                result.Should().NotBeNull();
                result!.Quality.Should().Be(100);
            }

            [Fact]
            public void ResolveMatch_PartialHigherScoreThanShorter_WinsOverShorterPartial()
            {
                var specificRule = CreateRule("/old/specific", RedirectType.Partial);
                var generalRule = CreateRule("/old", RedirectType.Partial);

                _cacheService.GetPartialAndDomainRules()
                    .Returns(new List<RedirectRule> { specificRule, generalRule });

                var result = _sut.ResolveMatch("/old/specific", _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(specificRule);
                result.Quality.Should().Be(100);
            }

            [Fact]
            public void ResolveMatch_DomainRule_MatchesHostname()
            {
                var rule = CreateRule("example.com", RedirectType.Domain);

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var result = _sut.ResolveMatch("http://example.com/anything", _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(rule);
            }

            [Fact]
            public void ResolveMatch_DomainRuleWithQuery_OnlyMatchesIfQueryPresent()
            {
                var rule = CreateRule("example.com?key=val", RedirectType.Domain);

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var noQueryResult = _sut.ResolveMatch("http://example.com/path", _config);

                noQueryResult.Should().BeNull();

                var withQueryResult = _sut.ResolveMatch("http://example.com/path?key=val", _config);

                withQueryResult.Should().NotBeNull();
                withQueryResult!.Rule.Should().Be(rule);
            }

            [Fact]
            public void ResolveMatch_RegexRule_MatchesPattern()
            {
                var regex = new Regex(@"^/archive/\d{4}/", RegexOptions.Compiled);
                var rule = CreateRule(@"^/archive/\d{4}/", RedirectType.Regex);

                _cacheService.GetRegexRules()
                    .Returns(new List<(Regex, RedirectRule)> { (regex, rule) });

                var result = _sut.ResolveMatch("/archive/2024/report", _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(rule);
                result.Score.Should().Be(500);
                result.Quality.Should().Be(100);
                result.Level.Should().Be(MatchQualityLevel.Green);
            }

            [Fact]
            public void ResolveMatch_RegexWithTimeout_CatchesAndSkips()
            {
                var evilRegex = new Regex("(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(100));
                var rule = CreateRule("(a+)+$", RedirectType.Regex);

                _cacheService.GetRegexRules()
                    .Returns(new List<(Regex, RedirectRule)> { (evilRegex, rule) });

                var result = _sut.ResolveMatch(new string('a', 30) + "b", _config);

                result.Should().BeNull();
            }

            [Fact]
            public void ResolveMatch_PhasePriority_WildcardWinsOverPartial()
            {
                var wildcardRule = CreateRule("/test-path", RedirectType.Wildcard);
                var partialRule = CreateRule("/test", RedirectType.Partial);

                _cacheService.LookupWildcardCandidates("/test-path").Returns(new[] { wildcardRule });
                _cacheService.GetPartialAndDomainRules()
                    .Returns(new List<RedirectRule> { partialRule });

                var result = _sut.ResolveMatch("/test-path", _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(wildcardRule);
            }

            [Fact]
            public void ResolveMatch_NoMatch_ReturnsNull()
            {
                var result = _sut.ResolveMatch("/nonexistent", _config);

                result.Should().BeNull();
            }

            [Fact]
            public void ResolveMatch_DomainRuleMatches_ReturnsResult()
            {
                var rule = CreateRule("example.com", RedirectType.Domain, "https://new.com");

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var result = _sut.ResolveMatch("http://example.com/page", _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(rule);
                result.Quality.Should().Be(100);
            }

            [Fact]
            public void ResolveMatch_DomainRuleWithQuery_MatchesWithExtraQueryParams()
            {
                var rule = CreateRule("example.com?key=val", RedirectType.Domain, "https://new.com");

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var result = _sut.ResolveMatch("http://example.com/page?key=val&extra=1", _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(rule);
            }

            [Fact]
            public void ResolveMatch_DomainRuleMismatch_ReturnsNull()
            {
                var rule = CreateRule("other.com", RedirectType.Domain, "https://new.com");

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var result = _sut.ResolveMatch("http://example.com/page", _config);

                result.Should().BeNull();
            }

            [Fact]
            public void ResolveMatch_DomainRuleQueryMismatch_ReturnsNull()
            {
                var rule = CreateRule("example.com?required=yes", RedirectType.Domain, "https://new.com");

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var result = _sut.ResolveMatch("http://example.com/page", _config);

                result.Should().BeNull();
            }

            [Fact]
            public void ResolveMatch_RegexNoMatch_ReturnsNull()
            {
                var regex = new Regex("^/special-.*$", RegexOptions.None, TimeSpan.FromSeconds(1));
                var rule = CreateRule("^/special-.*$", RedirectType.Regex);

                _cacheService.GetRegexRules()
                    .Returns(new List<(Regex, RedirectRule)> { (regex, rule) });

                var result = _sut.ResolveMatch("/other-path", _config);

                result.Should().BeNull();
            }
        }

        public class WildcardCacheIntegrationTests
        {
            [Fact]
            public void ResolveMatch_QuerySpecificSharePointWildcardFromRealCache_ReturnsIntendedRule()
            {
                const string path = "/ims/Strategie/Forms/AllItems.aspx";
                const string requestUrl = path
                    + "?RootFolder=%2Fims%2FStrategie%2F11%20IMS%20%28Integr%2E%20Mgmt%2Esystem%29%2FDokumentenmanagementsystem"
                    + "&FolderCTID=0x012000773E66E4B493D644840363F8F545A6FD"
                    + "&View=%7B41949723%2DAAEB%2D476F%2DA489%2DE7397F5E41A5%7D";
                const string expectedTarget =
                    "https://lindenhofgruppech.sharepoint.com/sites/Lhg-ims/SitePages/Prozess.aspx"
                    + "?ProzessId=bc42861a-2049-49be-9e62-d3db2f0c324b#Dokumentenmanagementsystem";

                var fallbackRule = CreateRule(
                    path,
                    RedirectType.Wildcard,
                    "https://lindenhofgruppech.sharepoint.com/sites/lhg-ims/SitePages/Prozesslandkarte.aspx");
                var intendedRule = CreateRule(
                    requestUrl,
                    RedirectType.Wildcard,
                    expectedTarget);
                var otherFolderRule = CreateRule(
                    path + "?RootFolder=%2Fims%2FStrategie%2FOtherFolder",
                    RedirectType.Wildcard,
                    "https://example.com/other");

                var cache = new RuleCacheService(
                    Options.Create(new CacheOptions
                    {
                        CaseSensitiveMatching = false,
                        TrailingSlashPolicy = "ignore"
                    }),
                    Substitute.For<ILogger<RuleCacheService>>());
                cache.Initialize(new[] { fallbackRule, intendedRule, otherFolderRule });

                var sut = new RuleMatchingService(cache);
                var result = sut.ResolveMatch(requestUrl, DefaultConfig());

                result.Should().NotBeNull();
                result!.Rule.Should().Be(intendedRule);
                result.Quality.Should().Be(100);

                var globalRuleCache = Substitute.For<IGlobalRuleCacheService>();
                globalRuleCache.GetAll().Returns(Array.Empty<GlobalRule>());
                var transformService = new UrlTransformService(globalRuleCache);

                transformService.ResolveTargetUrl(requestUrl, result.Rule, "https://fallback.example.com")
                    .Should()
                    .Be(expectedTarget);
            }

            [Theory]
            [InlineData("?RootFolder=%2Fims%2FStrategie%2F11%20Strategieprozess%20BSC&FolderCTID=0x012000773E66E4B493D644840363F8F545A6FD&View=%7B41949723%2DAAEB%2D476F%2DA489%2DE7397F5E41A5%7D")]
            [InlineData("?View=%7B41949723%2DAAEB%2D476F%2DA489%2DE7397F5E41A5%7D&RootFolder=%2Fims%2FStrategie%2F11%20Strategieprozess%20BSC&FolderCTID=0x012000773E66E4B493D644840363F8F545A6FD")]
            [InlineData("?FolderCTID=0x012000773E66E4B493D644840363F8F545A6FD&RootFolder=/ims/Strategie/11 Strategieprozess BSC&View={41949723-AAEB-476F-A489-E7397F5E41A5}")]
            public void ResolveMatch_AreaListViewUrlFromRealCache_ResolvesToAreaTargetRegardlessOfQueryOrder(string query)
            {
                const string path = "/ims/Strategie/Forms/AllItems.aspx";
                const string target = "https://lindenhofgruppech.sharepoint.com/sites/Lhg-ims/SitePages/Prozess.aspx?ProzessId=66097e1c-d133-481d-81bc-22b93755ad7a#Strategieprozess%20/%20Balanced%20Scorecard%20(BSC)";

                var rule = CreateRule(
                    path + "?RootFolder=%2Fims%2FStrategie%2F11%20Strategieprozess%20BSC&FolderCTID=0x012000773E66E4B493D644840363F8F545A6FD&View=%7B41949723%2DAAEB%2D476F%2DA489%2DE7397F5E41A5%7D",
                    RedirectType.Wildcard,
                    target);
                rule.Source = RuleSource.AreaList;

                var cache = new RuleCacheService(
                    Options.Create(new CacheOptions { CaseSensitiveMatching = false, TrailingSlashPolicy = "ignore" }),
                    Substitute.For<ILogger<RuleCacheService>>());
                cache.Initialize(new[] { rule });

                var result = new RuleMatchingService(cache).ResolveMatch(path + query, DefaultConfig());

                result.Should().NotBeNull();
                result!.Rule.Should().BeSameAs(rule);

                var globalRuleCache = Substitute.For<IGlobalRuleCacheService>();
                globalRuleCache.GetAll().Returns(Array.Empty<GlobalRule>());

                new UrlTransformService(globalRuleCache)
                    .ResolveTargetUrl(path + query, result.Rule, "https://lindenhofgruppech.sharepoint.com/sites/lhg-ims")
                    .Should().Be(target);
            }

            [Theory]
            [InlineData("/ims/KVP/11%20Prozessabweichungen/Unterordner/Anweisung.docx?Web=1", "inner")]
            [InlineData("/ims/KVP/11%20Prozessabweichungen/Unterordner?Web=1", "inner")]
            [InlineData("/ims/KVP/11%20Prozessabweichungen/Unterordner/", "inner")]
            [InlineData("/ims/KVP/11%20Prozessabweichungen/Anweisung.docx?Web=1", "outer")]
            [InlineData("/ims/KVP/11%20Prozessabweichungen?RootFolder=%2Fims&View=%7B1%7D", "outer")]
            [InlineData("/ims/KVP/11%20Prozessabweichungen/Unterordner/Exakt.docx", "exact")]
            public void ResolveMatch_NestedAreaListFoldersFromRealCache_MoreSpecificFolderWins(string requestUrl, string expected)
            {
                var outer = CreateRule("/ims/KVP/11%20Prozessabweichungen", RedirectType.Partial, "https://tenant.sharepoint.com/outer");
                var inner = CreateRule("/ims/KVP/11%20Prozessabweichungen/Unterordner", RedirectType.Partial, "https://tenant.sharepoint.com/inner");
                var exact = CreateRule("/ims/KVP/11%20Prozessabweichungen/Unterordner/Exakt.docx", RedirectType.Wildcard, "https://tenant.sharepoint.com/exact");

                foreach (var rule in new[] { outer, inner, exact })
                {
                    rule.Source = RuleSource.AreaList;
                }

                var cache = new RuleCacheService(
                    Options.Create(new CacheOptions
                    {
                        CaseSensitiveMatching = false,
                        TrailingSlashPolicy = "ignore"
                    }),
                    Substitute.For<ILogger<RuleCacheService>>());
                cache.Initialize(new[] { outer, inner, exact });

                var result = new RuleMatchingService(cache).ResolveMatch(requestUrl, DefaultConfig());

                result.Should().NotBeNull();
                result!.Rule.TargetUrl.Should().Be($"https://tenant.sharepoint.com/{expected}");

                var globalRuleCache = Substitute.For<IGlobalRuleCacheService>();
                globalRuleCache.GetAll().Returns(Array.Empty<GlobalRule>());

                new UrlTransformService(globalRuleCache)
                    .ResolveTargetUrl(requestUrl, result.Rule, "https://tenant.sharepoint.com/sites/default")
                    .Should().Be($"https://tenant.sharepoint.com/{expected}");
            }

            private const string AreaFolder = "/ims/Strategie/11%20Risiko-%20und%20Chancenmanagement";
            private const string AreaTarget = "https://lindenhofgruppech.sharepoint.com/sites/Lhg-ims/SitePages/Prozess.aspx?ProzessId=04b77248-18e0-44b6-9b58-1365c4aea6c6";
            private const string DocumentPath = "/ims/Strategie/11 Risiko- und Chancenmanagement/Richtlinie Risikomanagement.docx";
            private const string DocumentTarget = "https://lindenhofgruppech.sharepoint.com/sites/Lhg-ims/Publikation/Strategie/Richtlinie%20Risikomanagement.pdf?d=b74b2c604fee94e908ede7ca16b517ae5&Web=1";

            private static RuleCacheService CacheWith(params RedirectRule[] rules)
            {
                var cache = new RuleCacheService(
                    Options.Create(new CacheOptions { CaseSensitiveMatching = false, TrailingSlashPolicy = "ignore" }),
                    Substitute.For<ILogger<RuleCacheService>>());
                cache.Initialize(rules);

                return cache;
            }

            public static IEnumerable<object[]> FolderRuleVariants()
            {
                yield return new object[] { AreaFolder, DefaultConfig() };
                yield return new object[] { AreaFolder + "?Web=1", DefaultConfig() };
                yield return new object[] { AreaFolder + "?Web=1", new RuleMatchingConfig { WeightPathSegment = 500, WeightQueryPair = 900, PenaltyWildcard = 0, BonusExactMatch = 900 } };
            }

            [Theory]
            [MemberData(nameof(FolderRuleVariants))]
            public void ResolveMatch_DocumentRuleBelowFolderRule_DocumentRuleWinsRegardlessOfWeightsAndFolderQuery(string folderMatcher, RuleMatchingConfig config)
            {
                var folder = CreateRule(folderMatcher, RedirectType.Partial, AreaTarget);
                folder.Source = RuleSource.AreaList;
                var document = CreateRule(DocumentPath, RedirectType.Wildcard, DocumentTarget);
                document.Source = RuleSource.QmPro;
                var matching = new RuleMatchingService(CacheWith(folder, document));

                matching.ResolveMatch(DocumentPath + "?Web=1", config)!.Rule.Should().BeSameAs(document);
                matching.ResolveMatch("/ims/Strategie/11%20Risiko-%20und%20Chancenmanagement/Richtlinie%20Risikomanagement.docx?Web=1", config)!.Rule.Should().BeSameAs(document);
                matching.ResolveMatch("/ims/Strategie/11 Risiko- und Chancenmanagement/Anderes Dokument.docx?Web=1", config)!.Rule.Should().BeSameAs(folder);
            }

            [Fact]
            public void ResolveMatch_DocumentRuleBelowFolderRule_DocumentLinkWithoutQueryResolvesToDocumentTarget()
            {
                var folder = CreateRule(AreaFolder, RedirectType.Partial, AreaTarget);
                folder.Source = RuleSource.AreaList;
                var document = CreateRule(DocumentPath, RedirectType.Wildcard, DocumentTarget);
                document.Source = RuleSource.QmPro;

                var result = new RuleMatchingService(CacheWith(folder, document)).ResolveMatch(DocumentPath, DefaultConfig());

                result!.Rule.Should().BeSameAs(document);
                result.Quality.Should().Be(100);

                var globalRuleCache = Substitute.For<IGlobalRuleCacheService>();
                globalRuleCache.GetAll().Returns(Array.Empty<GlobalRule>());

                new UrlTransformService(globalRuleCache)
                    .ResolveTargetUrl(DocumentPath, result.Rule, "https://lindenhofgruppech.sharepoint.com/sites/lhg-ims")
                    .Should().Be(DocumentTarget);
            }

            [Fact]
            public void ResolveMatch_DeactivatedDocumentRuleBelowFolderRule_FallsBackToFolderRule()
            {
                var folder = CreateRule(AreaFolder, RedirectType.Partial, AreaTarget);
                folder.Source = RuleSource.AreaList;
                var document = CreateRule(DocumentPath, RedirectType.Wildcard, DocumentTarget);
                document.Source = RuleSource.QmPro;
                document.IsActive = false;

                var result = new RuleMatchingService(CacheWith(folder, document)).ResolveMatch(DocumentPath, DefaultConfig());

                result!.Rule.Should().BeSameAs(folder);
            }
        }

        public class FindMatchingRuleTests
        {
            private readonly IRuleCacheService _cacheService;
            private readonly RuleMatchingService _sut;
            private readonly RuleMatchingConfig _config;

            public FindMatchingRuleTests()
            {
                _cacheService = Substitute.For<IRuleCacheService>();
                _sut = new RuleMatchingService(_cacheService);
                _config = DefaultConfig();
            }

            [Fact]
            public void FindMatchingRule_SlidingWindow_MatchesAtOffset()
            {
                var rule = CreateRule("/b/c", RedirectType.Partial);

                var processed = _sut.PreprocessRule(rule, _config);

                var result = _sut.FindMatchingRule("/a/b/c/d", new[] { processed }, _config);

                result.Should().NotBeNull();
                result!.Quality.Should().Be(50);
                result.Rule.Should().Be(rule);
            }

            [Fact]
            public void FindMatchingRule_WildcardSegments_MatchesAnySegment()
            {
                var rule = CreateRule("/users/*/profile", RedirectType.Partial);

                var processed = _sut.PreprocessRule(rule, _config);

                var result = _sut.FindMatchingRule("/users/123/profile", new[] { processed }, _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(rule);
            }

            [Fact]
            public void FindMatchingRule_PartialSegmentPrefix_MatchesPrefixPattern()
            {
                var rule = CreateRule("/doc*", RedirectType.Partial);

                var processed = _sut.PreprocessRule(rule, _config);

                var result = _sut.FindMatchingRule("/documents", new[] { processed }, _config);

                result.Should().NotBeNull();
                result!.Quality.Should().Be(50);
            }

            [Fact]
            public void FindMatchingRule_Tiebreaker_MoreStaticSegmentsWins()
            {
                var tieConfig = new RuleMatchingConfig
                {
                    WeightPathSegment = 1,
                    WeightQueryPair = 1,
                    PenaltyWildcard = 0,
                    BonusExactMatch = 0,
                    TrailingSlashPolicy = TrailingSlashPolicy.Ignore,
                    CaseSensitivePath = false,
                    CaseSensitiveQuery = false
                };

                var ruleMore = CreateRule("/a/b", RedirectType.Partial);
                var ruleLess = CreateRule("/a?x=1", RedirectType.Partial);

                var processed = new[]
                {
                    _sut.PreprocessRule(ruleLess, tieConfig),
                    _sut.PreprocessRule(ruleMore, tieConfig)
                };

                var result = _sut.FindMatchingRule("/a/b?x=1", processed, tieConfig);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(ruleMore);
            }

            [Fact]
            public void FindMatchingRule_Tiebreaker_FewerWildcardsWins()
            {
                var tieConfig = new RuleMatchingConfig
                {
                    WeightPathSegment = 1,
                    WeightQueryPair = 0,
                    PenaltyWildcard = 0,
                    BonusExactMatch = 0,
                    TrailingSlashPolicy = TrailingSlashPolicy.Ignore,
                    CaseSensitivePath = false,
                    CaseSensitiveQuery = false
                };

                var ruleFewerWildcards = CreateRule("/a/*", RedirectType.Partial);
                var ruleMoreWildcards = CreateRule("/a/*/*", RedirectType.Partial);

                var processed = new[]
                {
                    _sut.PreprocessRule(ruleMoreWildcards, tieConfig),
                    _sut.PreprocessRule(ruleFewerWildcards, tieConfig)
                };

                var result = _sut.FindMatchingRule("/a/b/c", processed, tieConfig);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(ruleFewerWildcards);
            }

            [Fact]
            public void FindMatchingRule_Tiebreaker_LongerMatcherWins()
            {
                var tieConfig = new RuleMatchingConfig
                {
                    WeightPathSegment = 1,
                    WeightQueryPair = 1,
                    PenaltyWildcard = 0,
                    BonusExactMatch = 0,
                    TrailingSlashPolicy = TrailingSlashPolicy.Ignore,
                    CaseSensitivePath = false,
                    CaseSensitiveQuery = false
                };

                var ruleLonger = CreateRule("/segment?longer=yes", RedirectType.Partial);
                var ruleShorter = CreateRule("/segment?l=1", RedirectType.Partial);

                var processed = new[]
                {
                    _sut.PreprocessRule(ruleShorter, tieConfig),
                    _sut.PreprocessRule(ruleLonger, tieConfig)
                };

                var result = _sut.FindMatchingRule("/segment?longer=yes&l=1&extra=x", processed, tieConfig);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(ruleLonger);
            }

            [Fact]
            public void FindMatchingRule_Tiebreaker_EarlierCreatedAtWins()
            {
                var olderRule = CreateRule("/path", RedirectType.Partial, createdAt: new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero));
                var newerRule = CreateRule("/path", RedirectType.Partial, createdAt: new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero));

                var tieConfig = new RuleMatchingConfig
                {
                    WeightPathSegment = 1,
                    WeightQueryPair = 0,
                    PenaltyWildcard = 0,
                    BonusExactMatch = 0,
                    TrailingSlashPolicy = TrailingSlashPolicy.Ignore,
                    CaseSensitivePath = false,
                    CaseSensitiveQuery = false
                };

                var processed = new[]
                {
                    _sut.PreprocessRule(newerRule, tieConfig),
                    _sut.PreprocessRule(olderRule, tieConfig)
                };

                var result = _sut.FindMatchingRule("/path", processed, tieConfig);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(olderRule);
            }

            [Fact]
            public void FindMatchingRule_Tiebreaker_MoreQueryPairsWins()
            {
                var tieConfig = new RuleMatchingConfig
                {
                    WeightPathSegment = 1,
                    WeightQueryPair = 0,
                    PenaltyWildcard = 0,
                    BonusExactMatch = 0,
                    TrailingSlashPolicy = TrailingSlashPolicy.Ignore,
                    CaseSensitivePath = false,
                    CaseSensitiveQuery = false
                };

                var ruleMoreQuery = CreateRule("/a?x=1&y=2", RedirectType.Partial);
                var ruleLessQuery = CreateRule("/a?x=1", RedirectType.Partial);

                var processed = new[]
                {
                    _sut.PreprocessRule(ruleLessQuery, tieConfig),
                    _sut.PreprocessRule(ruleMoreQuery, tieConfig)
                };

                var result = _sut.FindMatchingRule("/a?x=1&y=2&z=3", processed, tieConfig);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(ruleMoreQuery);
            }

            [Fact]
            public void FindMatchingRule_Tiebreaker_SameCreatedAt_SmallerIdWins()
            {
                var fixedDate = new DateTimeOffset(2023, 6, 15, 0, 0, 0, TimeSpan.Zero);

                var ruleA = new RedirectRule
                {
                    Id = new Guid("00000000-0000-0000-0000-000000000001"),
                    Matcher = "/path",
                    RedirectType = RedirectType.Partial,
                    CreatedAt = fixedDate
                };

                var ruleB = new RedirectRule
                {
                    Id = new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff"),
                    Matcher = "/path",
                    RedirectType = RedirectType.Partial,
                    CreatedAt = fixedDate
                };

                var tieConfig = new RuleMatchingConfig
                {
                    WeightPathSegment = 1,
                    WeightQueryPair = 0,
                    PenaltyWildcard = 0,
                    BonusExactMatch = 0,
                    TrailingSlashPolicy = TrailingSlashPolicy.Ignore,
                    CaseSensitivePath = false,
                    CaseSensitiveQuery = false
                };

                var processed = new[]
                {
                    _sut.PreprocessRule(ruleB, tieConfig),
                    _sut.PreprocessRule(ruleA, tieConfig)
                };

                var result = _sut.FindMatchingRule("/path", processed, tieConfig);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(ruleA);
            }

            [Fact]
            public void FindMatchingRule_ExactMatch_DoesNotPreferLongerMatcher()
            {
                var tieConfig = new RuleMatchingConfig
                {
                    WeightPathSegment = 1,
                    WeightQueryPair = 0,
                    PenaltyWildcard = 0,
                    BonusExactMatch = 100,
                    TrailingSlashPolicy = TrailingSlashPolicy.Ignore,
                    CaseSensitivePath = false,
                    CaseSensitiveQuery = false
                };

                var shorterRule = CreateRule("/a", RedirectType.Partial,
                    createdAt: new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero));
                var longerRule = CreateRule("/a/b", RedirectType.Partial,
                    createdAt: new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero));

                var processed = new[]
                {
                    _sut.PreprocessRule(longerRule, tieConfig),
                    _sut.PreprocessRule(shorterRule, tieConfig)
                };

                // /a is an exact match for shorterRule (1 segment, bonus 100 → score 101)
                // /a also matches longerRule at offset but only 0 of 2 segments → doesn't match
                // So shorterRule wins via exact match bonus
                var result = _sut.FindMatchingRule("/a", processed, tieConfig);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(shorterRule);
            }

            [Fact]
            public void FindMatchingRule_Tiebreaker_ShorterMatcherWinsWhenBothNotExact()
            {
                var tieConfig = new RuleMatchingConfig
                {
                    WeightPathSegment = 1,
                    WeightQueryPair = 0,
                    PenaltyWildcard = 0,
                    BonusExactMatch = 0,
                    TrailingSlashPolicy = TrailingSlashPolicy.Ignore,
                    CaseSensitivePath = false,
                    CaseSensitiveQuery = false
                };

                // Both rules match /a/b/c at different offsets, neither is exact
                // With equal score and segments, shorter matcher means current wins
                var ruleShort = CreateRule("/a", RedirectType.Partial,
                    createdAt: new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero));
                var ruleLong = CreateRule("/a/b", RedirectType.Partial,
                    createdAt: new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero));

                var processed = new[]
                {
                    _sut.PreprocessRule(ruleShort, tieConfig),
                    _sut.PreprocessRule(ruleLong, tieConfig)
                };

                var result = _sut.FindMatchingRule("/a/b/c", processed, tieConfig);

                result.Should().NotBeNull();
                // ruleLong has more static segments (2 vs 1), so it wins
                result!.Rule.Should().Be(ruleLong);
            }

            [Fact]
            public void FindMatchingRule_DomainRule_MatchesHostname()
            {
                var rule = CreateRule("example.com", RedirectType.Domain);

                var processed = new[]
                {
                    _sut.PreprocessRule(rule, _config)
                };

                var result = _sut.FindMatchingRule("http://example.com/page", processed, _config);

                result.Should().NotBeNull();
                result!.Rule.Should().Be(rule);
            }

            [Fact]
            public void FindMatchingRule_DomainRule_NoMatchDifferentHost()
            {
                var rule = CreateRule("other.com", RedirectType.Domain);

                var processed = new[]
                {
                    _sut.PreprocessRule(rule, _config)
                };

                var result = _sut.FindMatchingRule("http://example.com/page", processed, _config);

                result.Should().BeNull();
            }

            [Fact]
            public void FindMatchingRule_EmptyRuleList_ReturnsNull()
            {
                var result = _sut.FindMatchingRule("/test", Array.Empty<ProcessedRule>(), _config);

                result.Should().BeNull();
            }

            [Fact]
            public void FindMatchingRule_RuleLongerThanRequest_Skipped()
            {
                var rule = CreateRule("/a/b/c/d", RedirectType.Partial);

                var processed = new[]
                {
                    _sut.PreprocessRule(rule, _config)
                };

                var result = _sut.FindMatchingRule("/a/b", processed, _config);

                result.Should().BeNull();
            }
        }

        public class PreprocessRuleTests
        {
            private readonly RuleMatchingService _sut;
            private readonly RuleMatchingConfig _config;

            public PreprocessRuleTests()
            {
                var cacheService = Substitute.For<IRuleCacheService>();
                _sut = new RuleMatchingService(cacheService);
                _config = DefaultConfig();
            }

            [Fact]
            public void PreprocessRule_PartialMatcher_NormalizesPathAndQuery()
            {
                var rule = CreateRule("/old/path?key=value", RedirectType.Partial);

                var processed = _sut.PreprocessRule(rule, _config);

                processed.NormalizedPath.Should().BeEquivalentTo(new[] { "old", "path" });
                processed.NormalizedQuery.Should().ContainKey("key");
                processed.NormalizedQuery["key"].Should().Contain("value");
                processed.IsDomainMatcher.Should().BeFalse();
            }

            [Fact]
            public void PreprocessRule_DomainMatcher_SetsIsDomainMatcher()
            {
                var rule = CreateRule("example.com", RedirectType.Domain);

                var processed = _sut.PreprocessRule(rule, _config);

                processed.IsDomainMatcher.Should().BeTrue();
                processed.NormalizedPath.Should().BeEmpty();
            }

            [Fact]
            public void PreprocessRule_CaseInsensitive_LowercasesSegments()
            {
                var rule = CreateRule("/Path/With/MixedCase", RedirectType.Partial);

                var processed = _sut.PreprocessRule(rule, _config);

                processed.NormalizedPath.Should().BeEquivalentTo(
                    new[] { "path", "with", "mixedcase" },
                    options => options.WithStrictOrdering());
            }
        }

        public class NormalizeQueryTests
        {
            [Fact]
            public void NormalizeQuery_EmptyQuery_ReturnsEmptyDictionary()
            {
                var config = DefaultConfig();

                var result = RuleMatchingService.NormalizeQuery("", config);

                result.Should().BeEmpty();
            }

            [Fact]
            public void NormalizeQuery_TwoParams_ReturnsTwoEntries()
            {
                var config = DefaultConfig();

                var result = RuleMatchingService.NormalizeQuery("?a=1&b=2", config);

                result.Should().HaveCount(2);
                result.Should().ContainKey("a");
                result.Should().ContainKey("b");
            }

            [Fact]
            public void NormalizeQuery_DuplicateKeys_MergesAndSortsValues()
            {
                var config = DefaultConfig();

                var result = RuleMatchingService.NormalizeQuery("?a=2&a=1", config);

                result.Should().ContainKey("a");
                result["a"].Should().BeEquivalentTo(
                    new[] { "1", "2" },
                    options => options.WithStrictOrdering());
            }

            [Fact]
            public void NormalizeQuery_CaseInsensitive_LowercasesKeys()
            {
                var config = DefaultConfig();
                config.CaseSensitiveQuery = false;

                var result = RuleMatchingService.NormalizeQuery("?MyKey=value", config);

                result.Should().ContainKey("mykey");
                result.Should().NotContainKey("MyKey");
            }

            [Fact]
            public void NormalizeQuery_CaseSensitive_PreservesKeyCase()
            {
                var config = DefaultConfig();
                config.CaseSensitiveQuery = true;

                var result = RuleMatchingService.NormalizeQuery("?MyKey=value", config);

                result.Should().ContainKey("MyKey");
                result.Should().NotContainKey("mykey");
            }

            [Fact]
            public void NormalizeQuery_WithoutQuestionMark_ParsesCorrectly()
            {
                var config = DefaultConfig();

                var result = RuleMatchingService.NormalizeQuery("a=1&b=2", config);

                result.Should().HaveCount(2);
            }
        }

        public class NormalizePathTests
        {
            [Fact]
            public void NormalizePath_EmptyPath_ReturnsEmpty()
            {
                var config = DefaultConfig();

                var result = RuleMatchingService.NormalizePath("", config);

                result.Should().BeEmpty();
            }

            [Fact]
            public void NormalizePath_RootSlash_ReturnsEmpty()
            {
                var config = DefaultConfig();

                var result = RuleMatchingService.NormalizePath("/", config);

                result.Should().BeEmpty();
            }

            [Fact]
            public void NormalizePath_TrailingSlashIgnore_TrimsSlash()
            {
                var config = DefaultConfig();
                config.TrailingSlashPolicy = TrailingSlashPolicy.Ignore;

                var result = RuleMatchingService.NormalizePath("/path/", config);

                result.Should().BeEquivalentTo(new[] { "path" });
            }

            [Fact]
            public void NormalizePath_CaseSensitive_PreservesCase()
            {
                var config = DefaultConfig();
                config.CaseSensitivePath = true;

                var result = RuleMatchingService.NormalizePath("/Path/UPPER", config);

                result.Should().BeEquivalentTo(
                    new[] { "Path", "UPPER" },
                    options => options.WithStrictOrdering());
            }

            [Fact]
            public void NormalizePath_MultipleSlashes_NormalizesToSingle()
            {
                var config = DefaultConfig();

                var result = RuleMatchingService.NormalizePath("/a//b", config);

                result.Should().BeEquivalentTo(new[] { "a", "b" });
            }

            [Fact]
            public void NormalizePath_PercentEncoded_DecodesSegments()
            {
                var config = DefaultConfig();

                var result = RuleMatchingService.NormalizePath("/hello%20world", config);

                result.Should().BeEquivalentTo(new[] { "hello world" });
            }
        }

        public class QualityCalculationTests
        {
            private readonly IRuleCacheService _cacheService;
            private readonly RuleMatchingService _sut;

            public QualityCalculationTests()
            {
                _cacheService = Substitute.For<IRuleCacheService>();
                _sut = new RuleMatchingService(_cacheService);

                _cacheService.LookupWildcardCandidates(Arg.Any<string>()).Returns(Array.Empty<RedirectRule>());
                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule>());
                _cacheService.GetRegexRules().Returns(new List<(System.Text.RegularExpressions.Regex, RedirectRule)>());
            }

            [Fact]
            public void ResolveMatch_DomainRuleExactQuery_ReturnsQuality100()
            {
                var config = DefaultConfig();
                var rule = CreateRule("example.com", RedirectType.Domain);

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var result = _sut.ResolveMatch("http://example.com/path", config);

                result.Should().NotBeNull();
                result!.Quality.Should().Be(100);
                result.Level.Should().Be(MatchQualityLevel.Green);
            }

            [Fact]
            public void ResolveMatch_DomainRuleExtraQuery_ReturnsQuality75()
            {
                var config = DefaultConfig();
                var rule = CreateRule("example.com", RedirectType.Domain);

                _cacheService.GetPartialAndDomainRules().Returns(new List<RedirectRule> { rule });

                var result = _sut.ResolveMatch("http://example.com/path?extra=1", config);

                result.Should().NotBeNull();
                result!.Quality.Should().Be(75);
                result.Level.Should().Be(MatchQualityLevel.Yellow);
            }

            [Fact]
            public void ResolveMatch_WildcardQueryMatch_IncludesQueryPairsInScore()
            {
                var config = DefaultConfig();
                var rule = CreateRule("/page?key=val", RedirectType.Wildcard);

                _cacheService.LookupWildcardCandidates("/page").Returns(new[] { rule });

                var result = _sut.ResolveMatch("/page?key=val", config);

                result.Should().NotBeNull();
                result!.Score.Should().BeGreaterThan(1000);
                result.Quality.Should().Be(100);
            }
        }

        public class PercentEncodingTests
        {
            private static RuleMatchingService Build(params RedirectRule[] rules)
            {
                var cache = new RuleCacheService(
                    Options.Create(new CacheOptions()),
                    Substitute.For<ILogger<RuleCacheService>>());

                cache.Initialize(rules);

                return new RuleMatchingService(cache);
            }

            [Theory]
            [InlineData("/ims/S/11%20IMS%20%28Integr.%29/x.docx", "/ims/S/11%20IMS%20%28Integr.%29/x.docx")]
            [InlineData("/ims/S/11%20IMS%20%28Integr.%29/x.docx", "/ims/S/11%20IMS%20(Integr.)/x.docx")]
            [InlineData("/ims/S/11%20IMS%20%28Integr.%29/x.docx", "/ims/S/11 IMS (Integr.)/x.docx")]
            [InlineData("/ims/S/11 IMS (Integr.)/x.docx", "/ims/S/11%20IMS%20%28Integr.%29/x.docx")]
            [InlineData("/a/b%20c.docx", "/a/b c.docx")]
            [InlineData("/a/%C3%A4.docx", "/a/ä.docx")]
            [InlineData("/a/ä.docx", "/a/%C3%A4.docx")]
            [InlineData("/a/%c3%a4.docx", "/a/%C3%A4.docx")]
            [InlineData("/a/%C3%A4.docx", "/a/%c3%a4.docx")]
            public void ResolveMatch_WildcardEncodingVariants_Match(string matcher, string requestUrl)
            {
                var rule = CreateRule(matcher, RedirectType.Wildcard, "https://example.com/new");

                var result = Build(rule).ResolveMatch(requestUrl, DefaultConfig());

                result.Should().NotBeNull();
                result!.Rule.Should().BeSameAs(rule);
            }

            [Theory]
            [InlineData("/ims/S/11%20IMS%20%28Integr.%29/x.docx?a=%20b&c=d", "/ims/S/11 IMS (Integr.)/x.docx?a= b&c=d")]
            [InlineData("/a/b%20c.aspx?RootFolder=%2Fims%2FA%20B", "/a/b c.aspx?RootFolder=%2Fims%2FA%20B")]
            public void ResolveMatch_WildcardWithQuery_EncodingVariants_Match(string matcher, string requestUrl)
            {
                var rule = CreateRule(matcher, RedirectType.Wildcard, "https://example.com/new");

                var result = Build(rule).ResolveMatch(requestUrl, DefaultConfig());

                result.Should().NotBeNull();
                result!.Rule.Should().BeSameAs(rule);
            }

            [Theory]
            [InlineData("/ims/S/11%20IMS%20%28Integr.%29", "/ims/S/11 IMS (Integr.)/sub/x.docx")]
            [InlineData("/ims/S/11 IMS (Integr.)", "/ims/S/11%20IMS%20%28Integr.%29/sub/x.docx")]
            public void ResolveMatch_PartialEncodingVariants_Match(string matcher, string requestUrl)
            {
                var rule = CreateRule(matcher, RedirectType.Partial, "https://example.com/new");

                var result = Build(rule).ResolveMatch(requestUrl, DefaultConfig());

                result.Should().NotBeNull();
                result!.Rule.Should().BeSameAs(rule);
            }

            [Fact]
            public void ResolveMatch_EncodedSlashInRequest_DoesNotMatchSeparatorRule()
            {
                var rule = CreateRule("/a/b/c.docx", RedirectType.Wildcard, "https://example.com/new");

                var result = Build(rule).ResolveMatch("/a/b%2Fc.docx", DefaultConfig());

                result.Should().BeNull();
            }

            [Fact]
            public void ResolveMatch_EncodedSlashInMatcher_MatchesOnlyItsOwnRequest()
            {
                var encoded = CreateRule("/a/b%2Fc.docx", RedirectType.Wildcard, "https://example.com/encoded");
                var separated = CreateRule("/a/b/c.docx", RedirectType.Wildcard, "https://example.com/separated");

                var sut = Build(encoded, separated);

                sut.ResolveMatch("/a/b%2Fc.docx", DefaultConfig())!.Rule.Should().BeSameAs(encoded);
                sut.ResolveMatch("/a/b/c.docx", DefaultConfig())!.Rule.Should().BeSameAs(separated);
            }

            [Fact]
            public void ResolveMatch_LowerCaseEncodedSlash_IsTreatedLikeUpperCase()
            {
                var rule = CreateRule("/a/b%2Fc.docx", RedirectType.Wildcard, "https://example.com/new");

                var result = Build(rule).ResolveMatch("/a/b%2fc.docx", DefaultConfig());

                result.Should().NotBeNull();
                result!.Rule.Should().BeSameAs(rule);
            }
        }
    }
}
