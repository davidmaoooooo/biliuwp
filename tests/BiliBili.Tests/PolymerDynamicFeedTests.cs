using System.Linq;
using BiliBili.UWP.Modules;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;

namespace BiliBili.Tests
{
    /// <summary>
    /// 关注动态流：聚合流 items → 旧 cards 结构。
    /// 夹具是真实响应的裁剪版（type/id/author/dynamic/stat 原样保留，去掉了头像图层等渲染无关字段）。
    /// </summary>
    [TestClass]
    public class PolymerDynamicFeedTests
    {
        private static PolymerDynamicFeed.Page ParseFixture()
        {
            var root = JObject.Parse(TestRepository.ReadFixture("polymer_feed_p1.json"));
            return PolymerDynamicFeed.ParsePage(root["data"] as JObject);
        }

        private static JObject CardOf(PolymerDynamicFeed.Page page, int legacyType)
        {
            return page.Cards.First(card => (int)card["desc"]["type"] == legacyType);
        }

        private static JObject CardJson(JObject legacyCard)
        {
            return JObject.Parse((string)legacyCard["card"]);
        }

        [TestMethod]
        public void ParsePage_ReadsCursorAndCards()
        {
            var page = ParseFixture();
            Assert.IsTrue(page.HasMore, "has_more 应透传");
            Assert.IsFalse(string.IsNullOrEmpty(page.Offset), "offset 应透传");
            Assert.AreEqual(4, page.Cards.Count, "四种类型各一条");
        }

        [TestMethod]
        public void ParsePage_EveryCardCarriesAuthorAndTime()
        {
            foreach (var card in ParseFixture().Cards)
            {
                var desc = (JObject)card["desc"];
                Assert.IsTrue((long)desc["dynamic_id"] > 0, "dynamic_id");
                Assert.IsTrue((long)desc["timestamp"] > 0, "timestamp");
                Assert.IsFalse(string.IsNullOrEmpty((string)desc["user_profile"]["info"]["uname"]), "uname");
                Assert.IsFalse(string.IsNullOrEmpty((string)desc["user_profile"]["info"]["face"]), "face");
            }
        }

        [TestMethod]
        public void VideoCard_KeepsTitleCoverOwnerAndStat()
        {
            var card = CardJson(CardOf(ParseFixture(), 8));
            Assert.IsFalse(string.IsNullOrEmpty((string)card["title"]), "title");
            Assert.IsFalse(string.IsNullOrEmpty((string)card["pic"]), "pic");
            Assert.IsTrue((long)card["aid"] > 0, "aid");
            Assert.IsFalse(string.IsNullOrEmpty((string)card["owner"]["name"]), "owner.name");
            Assert.IsTrue((long)card["stat"]["view"] >= 0, "stat.view");
            Assert.IsTrue((long)card["duration"] >= 0, "duration");
        }

        [TestMethod]
        public void OpusDrawCard_KeepsBodyAndPictures()
        {
            // 2025 之后图文/纯文字的主路径是 MAJOR_TYPE_OPUS，正文在 opus.summary.text
            var card = CardJson(CardOf(ParseFixture(), 2));
            Assert.IsFalse(string.IsNullOrEmpty((string)card["item"]["description"]), "正文不能为空");
            Assert.IsTrue((int)card["item"]["pictures_count"] > 0, "pictures_count");
            Assert.IsFalse(string.IsNullOrEmpty((string)card["item"]["pictures"][0]["img_src"]), "第一张图");
            Assert.IsFalse(string.IsNullOrEmpty((string)card["user"]["name"]), "user.name");
        }

        [TestMethod]
        public void ForwardCard_ConvertsOriginRecursively()
        {
            var card = CardJson(CardOf(ParseFixture(), 1));
            Assert.IsFalse(string.IsNullOrEmpty((string)card["item"]["content"]), "转发正文");
            Assert.AreEqual(8, (int)card["item"]["orig_type"], "原动态是视频");
            Assert.IsTrue((long)card["item"]["orig_dy_id"] > 0, "原动态 id");
            var origin = JObject.Parse((string)card["origin"]);
            Assert.IsFalse(string.IsNullOrEmpty((string)origin["title"]), "原动态标题");
        }

        [TestMethod]
        public void ForwardCard_CarriesEmojiDetails()
        {
            var card = CardOf(ParseFixture(), 1);
            var details = card["display"]["emoji_info"]["emoji_details"];
            Assert.IsNotNull(details, "转发正文里的表情要能渲染");
            Assert.AreEqual("[喜极而泣]", (string)details[0]["emoji_name"]);
            Assert.IsFalse(string.IsNullOrEmpty((string)details[0]["url"]), "表情图片地址");
        }

        [TestMethod]
        public void ArticleCard_KeepsTitleSummaryAndBanner()
        {
            var card = CardJson(CardOf(ParseFixture(), 64));
            Assert.IsFalse(string.IsNullOrEmpty((string)card["title"]), "title");
            Assert.IsFalse(string.IsNullOrEmpty((string)card["summary"]), "summary");
            Assert.IsFalse(string.IsNullOrEmpty((string)card["banner_url"]), "banner_url");
            Assert.IsTrue((long)card["id"] > 0, "id");
        }

        [TestMethod]
        public void WordCard_KeepsPlainText()
        {
            var item = new JObject
            {
                ["type"] = "DYNAMIC_TYPE_WORD",
                ["id_str"] = "123456",
                ["visible"] = true,
                ["basic"] = new JObject { ["rid_str"] = "123456" },
                ["modules"] = new JObject
                {
                    ["module_author"] = new JObject
                    {
                        ["mid"] = 42,
                        ["name"] = "作者",
                        ["face"] = "https://i0.hdslb.com/bfs/face/a.jpg",
                        ["pub_ts"] = 1700000000
                    },
                    ["module_dynamic"] = new JObject
                    {
                        ["desc"] = new JObject { ["text"] = "一条纯文字动态" }
                    },
                    ["module_stat"] = new JObject
                    {
                        ["comment"] = new JObject { ["count"] = 7 },
                        ["like"] = new JObject { ["count"] = 9 }
                    }
                }
            };
            var page = PolymerDynamicFeed.ParsePage(new JObject { ["items"] = new JArray(item) });
            Assert.AreEqual(1, page.Cards.Count);
            Assert.AreEqual(4, (int)page.Cards[0]["desc"]["type"]);
            var card = CardJson(page.Cards[0]);
            Assert.AreEqual("一条纯文字动态", (string)card["item"]["description"]);
            Assert.AreEqual(7, (int)page.Cards[0]["desc"]["comment"]);
        }

        [TestMethod]
        public void BangumiCard_MapsSeasonBlock()
        {
            var item = new JObject
            {
                ["type"] = "DYNAMIC_TYPE_PGC",
                ["id_str"] = "2001",
                ["modules"] = new JObject
                {
                    ["module_author"] = new JObject { ["mid"] = 1, ["name"] = "up", ["pub_ts"] = 1700000000 },
                    ["module_dynamic"] = new JObject
                    {
                        ["major"] = new JObject
                        {
                            ["type"] = "MAJOR_TYPE_PGC",
                            ["pgc"] = new JObject
                            {
                                ["title"] = "某番剧",
                                ["cover"] = "https://i0.hdslb.com/bfs/bangumi/x.jpg",
                                ["season_id"] = 555
                            }
                        }
                    }
                }
            };
            var page = PolymerDynamicFeed.ParsePage(new JObject { ["items"] = new JArray(item) });
            Assert.AreEqual(512, (int)page.Cards[0]["desc"]["type"]);
            var card = CardJson(page.Cards[0]);
            Assert.AreEqual("某番剧", (string)card["season"]["title"]);
            Assert.AreEqual(555, (int)card["season"]["season_id"]);
            Assert.IsFalse(string.IsNullOrEmpty((string)card["season"]["cover"]));
        }

        [TestMethod]
        public void LiveCard_UnwrapsNestedContent()
        {
            var liveContent = new JObject
            {
                ["live_play_info"] = new JObject
                {
                    ["title"] = "直播标题",
                    ["cover"] = "https://i0.hdslb.com/bfs/live/c.jpg",
                    ["link"] = "https://live.bilibili.com/1",
                    ["host_info"] = new JObject { ["name"] = "主播", ["face"] = "https://i0.hdslb.com/bfs/face/h.jpg" }
                }
            };
            var item = new JObject
            {
                ["type"] = "DYNAMIC_TYPE_LIVE_RCMD",
                ["id_str"] = "3001",
                ["modules"] = new JObject
                {
                    ["module_author"] = new JObject { ["mid"] = 1, ["name"] = "主播", ["pub_ts"] = 1700000000 },
                    ["module_dynamic"] = new JObject
                    {
                        ["major"] = new JObject
                        {
                            ["type"] = "MAJOR_TYPE_LIVE_RCMD",
                            ["live_rcmd"] = new JObject { ["content"] = liveContent.ToString(Newtonsoft.Json.Formatting.None) }
                        }
                    }
                }
            };
            var page = PolymerDynamicFeed.ParsePage(new JObject { ["items"] = new JArray(item) });
            Assert.AreEqual(2048, (int)page.Cards[0]["desc"]["type"]);
            var card = CardJson(page.Cards[0]);
            Assert.AreEqual("直播标题", (string)card["title"]);
            Assert.AreEqual("主播", (string)card["uname"]);
        }

        [TestMethod]
        public void UnknownType_FallsBackToTextCard()
        {
            var item = new JObject
            {
                ["type"] = "DYNAMIC_TYPE_SOMETHING_NEW",
                ["id_str"] = "4001",
                ["modules"] = new JObject
                {
                    ["module_author"] = new JObject { ["mid"] = 1, ["name"] = "up", ["pub_ts"] = 1700000000 },
                    ["module_dynamic"] = new JObject
                    {
                        ["desc"] = new JObject { ["text"] = "兜底正文" }
                    }
                }
            };
            var page = PolymerDynamicFeed.ParsePage(new JObject { ["items"] = new JArray(item) });
            Assert.AreEqual(4, (int)page.Cards[0]["desc"]["type"]);
            Assert.AreEqual("兜底正文", (string)CardJson(page.Cards[0])["item"]["description"]);
        }

        [TestMethod]
        public void EmojiNodes_BecomeEmojiDetails()
        {
            var item = new JObject
            {
                ["type"] = "DYNAMIC_TYPE_WORD",
                ["id_str"] = "5001",
                ["modules"] = new JObject
                {
                    ["module_author"] = new JObject { ["mid"] = 1, ["name"] = "up", ["pub_ts"] = 1700000000 },
                    ["module_dynamic"] = new JObject
                    {
                        ["desc"] = new JObject
                        {
                            ["text"] = "好耶[笑哭]",
                            ["rich_text_nodes"] = new JArray(
                                new JObject { ["type"] = "RICH_TEXT_NODE_TYPE_TEXT", ["text"] = "好耶" },
                                new JObject
                                {
                                    ["type"] = "RICH_TEXT_NODE_TYPE_EMOJI",
                                    ["text"] = "[笑哭]",
                                    ["emoji"] = new JObject
                                    {
                                        ["text"] = "[笑哭]",
                                        ["icon_url"] = "https://i0.hdslb.com/bfs/emote/x.png"
                                    }
                                })
                        }
                    }
                }
            };
            var details = PolymerDynamicFeed.BuildEmojiDetails(item);
            Assert.AreEqual(1, details.Count);
            Assert.AreEqual("[笑哭]", (string)details[0]["emoji_name"]);
            Assert.AreEqual("https://i0.hdslb.com/bfs/emote/x.png", (string)details[0]["url"]);
        }

        [TestMethod]
        public void BuildParameter_OmitsEmptyOffsetAndEscapesOpaqueCursor()
        {
            var first = PolymerDynamicFeed.BuildParameter(PolymerDynamicFeed.All, null);
            StringAssert.Contains(first, "type=all");
            Assert.IsFalse(first.Contains("&offset="), "第一页不带 offset");

            var next = PolymerDynamicFeed.BuildParameter(PolymerDynamicFeed.Video, "a+b/c=");
            StringAssert.Contains(next, "type=video");
            StringAssert.Contains(next, "offset=a%2Bb%2Fc%3D", "游标只转义一次");
        }

        [TestMethod]
        public void ParsePage_SkipsInvisibleAndKeepsEmptyPage()
        {
            var hidden = new JObject
            {
                ["type"] = "DYNAMIC_TYPE_WORD",
                ["id_str"] = "6001",
                ["visible"] = false,
                ["modules"] = new JObject()
            };
            var page = PolymerDynamicFeed.ParsePage(new JObject
            {
                ["items"] = new JArray(hidden),
                ["has_more"] = false,
                ["offset"] = ""
            });
            Assert.AreEqual(0, page.Cards.Count);
            Assert.IsFalse(page.HasMore);
        }
    }
}
