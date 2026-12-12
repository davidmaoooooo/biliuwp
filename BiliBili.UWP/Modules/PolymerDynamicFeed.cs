using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BiliBili.UWP.Modules
{
    /// <summary>
    /// 关注动态流（x/polymer/web-dynamic/v1/feed/all）到旧卡片结构的转换。
    ///
    /// 旧接口 dynamic_svr/v1/dynamic_svr/dynamic_history 已经下线（HTTP 404），
    /// 只有 dynamic_new 还能取第一页，所以翻页必须换成 web 聚合流。
    /// 聚合流的 items 与旧的 cards 字段名不同，这里把每条 item 还原成
    /// DynamicControls 已经在用的 cards 形状（desc + card + extend_json），
    /// 渲染层与模板不用改动。
    ///
    /// 纯逻辑：只依赖 Newtonsoft.Json，不碰 UWP API，测试项目直接链接编译。
    /// </summary>
    public static class PolymerDynamicFeed
    {
        /// <summary>综合动态（旧 type=268435455）。</summary>
        public const string All = "all";

        /// <summary>视频动态（旧 type_list=8,512,4099）。</summary>
        public const string Video = "video";

        private const string Features =
            "itemOpusStyle,listOnlyfans,opusBigCover,onlyfansVote,decorationCard,onlyfansAssetsV2," +
            "forwardListHidden,ugcDelete,onlyfansQaCard,commentsNewVersion,avatarAutoTheme," +
            "sunflowerStyle,cardsEnhance,eva3CardOpus,eva3CardVideo,eva3CardComment";

        /// <summary>聚合流的一页：已转换的旧卡片、下一页游标、是否还有更多。</summary>
        public sealed class Page
        {
            public Page()
            {
                Cards = new List<JObject>();
            }

            public List<JObject> Cards { get; private set; }

            public string Offset { get; set; }

            public bool HasMore { get; set; }
        }

        /// <summary>web 聚合流请求参数；offset 为空表示第一页。</summary>
        public static string BuildParameter(string type, string offset)
        {
            var parameter = "type=" + (string.IsNullOrEmpty(type) ? All : type)
                + "&page=1&timezone_offset=-480&platform=web&features=" + Features;
            if (!string.IsNullOrEmpty(offset))
            {
                parameter += "&offset=" + Uri.EscapeDataString(offset);
            }
            return parameter;
        }

        /// <summary>
        /// 解析一页。data 是响应里的 data 对象；items 缺失算空页，不是失败。
        /// </summary>
        public static Page ParsePage(JObject data)
        {
            var page = new Page();
            if (data == null)
            {
                return page;
            }
            var items = data["items"] as JArray;
            if (items != null)
            {
                foreach (var token in items)
                {
                    var item = token as JObject;
                    if (item == null)
                    {
                        continue;
                    }
                    // visible=false 的条目（被折叠/删除）没有渲染价值，直接跳过
                    var visible = item["visible"];
                    if (visible != null && visible.Type == JTokenType.Boolean && !visible.Value<bool>())
                    {
                        continue;
                    }
                    var card = ToLegacyCard(item);
                    if (card != null)
                    {
                        page.Cards.Add(card);
                    }
                }
            }
            var offset = data["offset"];
            page.Offset = offset == null || offset.Type == JTokenType.Null ? null : offset.ToString();
            var hasMore = data["has_more"];
            page.HasMore = hasMore != null && hasMore.Type == JTokenType.Boolean && hasMore.Value<bool>();
            return page;
        }

        /// <summary>
        /// 把一条聚合流 item 还原成旧 cards[] 元素：{ desc, card, extend_json }。
        /// card 与 extend_json 在旧结构里是 JSON 字符串，渲染层会再反序列化。
        /// </summary>
        public static JObject ToLegacyCard(JObject item)
        {
            if (item == null)
            {
                return null;
            }
            var type = LegacyType(item);
            var desc = BuildDesc(item, type);
            var card = BuildCard(item, type);
            var result = new JObject
            {
                ["desc"] = desc,
                ["card"] = card == null ? "{}" : card.ToString(Formatting.None),
                ["extend_json"] = BuildExtend(item).ToString(Formatting.None)
            };
            // 表情：[笑哭] 这类占位文本要换成图片，渲染层从 display 里取
            var emoji = BuildEmojiDetails(item);
            if (emoji.Count > 0)
            {
                result["display"] = new JObject
                {
                    ["emoji_info"] = new JObject
                    {
                        ["emoji_details"] = new JArray(emoji.ToArray())
                    }
                };
            }
            return result;
        }

        // ---------------- desc ----------------

        private static JObject BuildDesc(JObject item, int type)
        {
            var author = Get(item, "modules", "module_author") as JObject ?? new JObject();
            var stat = Get(item, "modules", "module_stat") as JObject ?? new JObject();
            var orig = item["orig"] as JObject;
            var verify = author["official_verify"] as JObject;

            var info = new JObject
            {
                ["uid"] = Long(author["mid"]),
                ["uname"] = Str(author["name"]),
                ["face"] = Str(author["face"])
            };
            var profile = new JObject
            {
                ["info"] = info,
                ["card"] = new JObject
                {
                    ["official_verify"] = new JObject
                    {
                        ["type"] = verify == null ? -1 : Int(verify["type"], -1)
                    }
                }
            };

            var desc = new JObject
            {
                ["uid"] = Long(author["mid"]),
                ["type"] = type,
                ["rid"] = Long(Get(item, "basic", "rid_str")),
                ["view"] = 0,
                ["repost"] = Int(Get(stat, "forward", "count"), 0),
                ["comment"] = Int(Get(stat, "comment", "count"), 0),
                ["like"] = Int(Get(stat, "like", "count"), 0),
                ["is_liked"] = Int(Get(stat, "like", "status"), 0) == 1 ? 1 : 0,
                ["dynamic_id"] = Long(item["id_str"]),
                ["timestamp"] = Long(author["pub_ts"]),
                ["orig_dy_id"] = orig == null ? 0 : Long(orig["id_str"]),
                ["orig_type"] = orig == null ? 0 : LegacyType(orig),
                ["dynamic_id_str"] = Str(item["id_str"]),
                ["rid_str"] = Str(Get(item, "basic", "rid_str")),
                ["user_profile"] = profile,
                ["origin"] = null,
                ["bvid"] = "",
                ["previous"] = null
            };
            return desc;
        }

        // ---------------- card ----------------

        private static JObject BuildCard(JObject item, int type)
        {
            switch (type)
            {
                case 8:
                    return BuildVideoCard(item);
                case 64:
                    return BuildArticleCard(item);
                case 1:
                    return BuildForwardCard(item);
                case 512:
                case 4099:
                    return BuildBangumiCard(item);
                case 256:
                    return BuildMusicCard(item);
                case 2048:
                    return BuildWebCard(item);
                default:
                    return BuildTextCard(item);
            }
        }

        private static JObject BuildVideoCard(JObject item)
        {
            var major = Get(item, "modules", "module_dynamic", "major") as JObject;
            var archive = (major == null ? null : (major["archive"] ?? major["ugc_season"])) as JObject
                          ?? new JObject();
            var author = Get(item, "modules", "module_author") as JObject ?? new JObject();
            var stat = Get(item, "modules", "module_stat") as JObject ?? new JObject();
            var aid = Long(archive["aid"]);
            var card = new JObject
            {
                ["aid"] = aid,
                ["cid"] = 0,
                ["ctime"] = Long(author["pub_ts"]),
                ["desc"] = Str(archive["desc"]),
                ["duration"] = DurationSeconds(Str(archive["duration_text"])),
                ["dynamic"] = BodyText(item),
                ["first_frame"] = "",
                ["jump_url"] = Str(archive["jump_url"]),
                ["owner"] = new JObject
                {
                    ["face"] = Str(author["face"]),
                    ["mid"] = Long(author["mid"]),
                    ["name"] = Str(author["name"])
                },
                ["pic"] = Str(archive["cover"]),
                ["pubdate"] = Long(author["pub_ts"]),
                ["stat"] = new JObject
                {
                    ["aid"] = aid,
                    ["coin"] = 0,
                    ["danmaku"] = Long(Get(archive, "stat", "danmaku")),
                    ["dislike"] = 0,
                    ["favorite"] = 0,
                    ["like"] = Int(Get(stat, "like", "count"), 0),
                    ["reply"] = Int(Get(stat, "comment", "count"), 0),
                    ["share"] = 0,
                    ["view"] = Long(Get(archive, "stat", "play"))
                },
                ["title"] = Str(archive["title"]),
                ["tname"] = "",
                ["videos"] = 1
            };
            return card;
        }

        private static JObject BuildArticleCard(JObject item)
        {
            var major = Get(item, "modules", "module_dynamic", "major") as JObject;
            var article = (major == null ? null : major["article"]) as JObject ?? new JObject();
            var opus = (major == null ? null : major["opus"]) as JObject ?? new JObject();
            var author = Get(item, "modules", "module_author") as JObject ?? new JObject();
            var stat = Get(item, "modules", "module_stat") as JObject ?? new JObject();

            var covers = new JArray();
            var articleCovers = article["covers"] as JArray;
            if (articleCovers != null)
            {
                foreach (var cover in articleCovers)
                {
                    covers.Add(cover.ToString());
                }
            }
            var opusPics = opus["pics"] as JArray;
            if (opusPics != null)
            {
                foreach (var pic in opusPics)
                {
                    var url = Str(pic["url"]);
                    if (!string.IsNullOrEmpty(url))
                    {
                        covers.Add(url);
                    }
                }
            }

            var title = Str(article["title"]);
            if (string.IsNullOrEmpty(title))
            {
                title = Str(opus["title"]);
            }
            var summary = Str(article["desc"]);
            if (string.IsNullOrEmpty(summary))
            {
                summary = BodyText(item);
            }
            var id = Long(article["id"]);
            if (id == 0)
            {
                id = Long(item["id_str"]);
            }
            return new JObject
            {
                ["id"] = id,
                ["title"] = title,
                ["summary"] = summary,
                ["author"] = new JObject
                {
                    ["mid"] = Long(author["mid"]),
                    ["name"] = Str(author["name"]),
                    ["face"] = Str(author["face"])
                },
                ["image_urls"] = covers,
                ["banner_url"] = covers.Count > 0 ? covers[0].ToString() : "",
                ["publish_time"] = Long(author["pub_ts"]),
                ["ctime"] = Long(author["pub_ts"]),
                ["stats"] = new JObject
                {
                    ["like"] = Int(Get(stat, "like", "count"), 0),
                    ["reply"] = Int(Get(stat, "comment", "count"), 0),
                    ["view"] = Long(Get(article, "stat", "view"))
                }
            };
        }

        private static JObject BuildForwardCard(JObject item)
        {
            var author = Get(item, "modules", "module_author") as JObject ?? new JObject();
            var stat = Get(item, "modules", "module_stat") as JObject ?? new JObject();
            var orig = item["orig"] as JObject;
            JObject originCard = null;
            if (orig != null)
            {
                originCard = BuildCard(orig, LegacyType(orig));
            }
            var ctrl = BuildCtrl(item);
            return new JObject
            {
                ["user"] = new JObject
                {
                    ["uid"] = Long(author["mid"]),
                    ["uname"] = Str(author["name"]),
                    ["face"] = Str(author["face"])
                },
                ["item"] = new JObject
                {
                    ["rp_id"] = Long(item["id_str"]),
                    ["uid"] = Long(author["mid"]),
                    ["content"] = BodyText(item),
                    ["ctrl"] = ctrl.Count == 0 ? "" : ctrl.ToString(Formatting.None),
                    ["reply"] = Int(Get(stat, "comment", "count"), 0),
                    ["orig_type"] = orig == null ? 0 : LegacyType(orig),
                    ["orig_dy_id"] = orig == null ? 0 : Long(orig["id_str"]),
                    ["pre_dy_id"] = orig == null ? 0 : Long(orig["id_str"]),
                    ["miss"] = 0,
                    ["tips"] = ""
                },
                ["origin"] = originCard == null ? "" : originCard.ToString(Formatting.None),
                ["origin_extend_json"] = "",
                ["origin_user"] = null
            };
        }

        private static JObject BuildBangumiCard(JObject item)
        {
            var major = Get(item, "modules", "module_dynamic", "major") as JObject;
            var pgc = (major == null ? null : major["pgc"]) as JObject ?? new JObject();
            var cover = Str(pgc["cover"]);
            var title = Str(pgc["title"]);
            return new JObject
            {
                ["index"] = "",
                ["cover"] = cover,
                ["new_desc"] = string.IsNullOrEmpty(title) ? BodyText(item) : title,
                ["season"] = new JObject
                {
                    ["cover"] = cover,
                    ["title"] = title,
                    ["season_id"] = Long(pgc["season_id"])
                },
                ["apiSeasonInfo"] = new JObject
                {
                    ["title"] = title,
                    ["season_id"] = Long(pgc["season_id"]),
                    ["cover"] = cover
                }
            };
        }

        private static JObject BuildMusicCard(JObject item)
        {
            var major = Get(item, "modules", "module_dynamic", "major") as JObject;
            var music = (major == null ? null : major["music"]) as JObject ?? new JObject();
            var author = Get(item, "modules", "module_author") as JObject ?? new JObject();
            return new JObject
            {
                ["id"] = Long(music["id"]),
                ["title"] = Str(music["title"]),
                ["cover"] = Str(music["cover"]),
                ["intro"] = BodyText(item),
                ["upper"] = Str(author["name"]),
                ["upperAvatar"] = Str(author["face"]),
                ["upId"] = Str(author["mid"])
            };
        }

        private static JObject BuildWebCard(JObject item)
        {
            var major = Get(item, "modules", "module_dynamic", "major") as JObject;
            var live = (major == null ? null : major["live_rcmd"]) as JObject ?? new JObject();
            var author = Get(item, "modules", "module_author") as JObject ?? new JObject();
            JObject playInfo = null;
            var content = Str(live["content"]);
            if (!string.IsNullOrEmpty(content))
            {
                try
                {
                    var inner = JObject.Parse(content);
                    playInfo = inner["live_play_info"] as JObject;
                }
                catch (JsonException)
                {
                    playInfo = null;
                }
            }
            var host = playInfo == null ? null : playInfo["host_info"] as JObject;
            return new JObject
            {
                ["title"] = playInfo == null ? "" : Str(playInfo["title"]),
                ["cover_url"] = playInfo == null ? "" : Str(playInfo["cover"]),
                ["desc_text"] = BodyText(item),
                ["target_url"] = playInfo == null ? "" : Str(playInfo["link"]),
                ["uname"] = host != null && !string.IsNullOrEmpty(Str(host["name"]))
                    ? Str(host["name"]) : Str(author["name"]),
                ["face"] = host != null && !string.IsNullOrEmpty(Str(host["face"]))
                    ? Str(host["face"]) : Str(author["face"]),
                ["content"] = BodyText(item)
            };
        }

        private static JObject BuildTextCard(JObject item)
        {
            var author = Get(item, "modules", "module_author") as JObject ?? new JObject();
            var stat = Get(item, "modules", "module_stat") as JObject ?? new JObject();
            var pics = BuildPictures(item);
            return new JObject
            {
                ["item"] = new JObject
                {
                    ["id"] = 0,
                    ["description"] = BodyText(item),
                    ["pictures"] = pics,
                    ["pictures_count"] = pics.Count,
                    ["reply"] = Int(Get(stat, "comment", "count"), 0),
                    ["upload_time"] = Long(author["pub_ts"]),
                    ["dynamic_id"] = Long(item["id_str"])
                },
                ["user"] = new JObject
                {
                    ["uid"] = Long(author["mid"]),
                    ["name"] = Str(author["name"]),
                    ["head_url"] = Str(author["face"])
                }
            };
        }

        private static JArray BuildPictures(JObject item)
        {
            var pictures = new JArray();
            var draw = Get(item, "modules", "module_dynamic", "major", "draw", "items") as JArray;
            if (draw != null)
            {
                foreach (var pic in draw)
                {
                    pictures.Add(Picture(Str(pic["src"]), pic["width"], pic["height"]));
                }
            }
            var opus = Get(item, "modules", "module_dynamic", "major", "opus", "pics") as JArray;
            if (opus != null)
            {
                foreach (var pic in opus)
                {
                    pictures.Add(Picture(Str(pic["url"]), pic["width"], pic["height"]));
                }
            }
            return pictures;
        }

        private static JObject Picture(string src, JToken width, JToken height)
        {
            return new JObject
            {
                ["img_src"] = src,
                ["img_width"] = Str(width),
                ["img_height"] = Str(height),
                ["img_size"] = "0"
            };
        }

        // ---------------- 文本 / 表情 / @ ----------------

        /// <summary>
        /// 正文：聚合流把纯文字、图文、专栏的正文分散在 module_dynamic.desc.text
        /// 和 major.opus.summary.text 两处，后者在 2025 年之后是主路径。
        /// </summary>
        private static string BodyText(JObject item)
        {
            var text = Str(Get(item, "modules", "module_dynamic", "desc", "text"));
            if (!string.IsNullOrEmpty(text))
            {
                return text;
            }
            return Str(Get(item, "modules", "module_dynamic", "major", "opus", "summary", "text"));
        }

        /// <summary>@ / 话题 / 链接的点击区域；旧渲染层按 location+length 切正文。</summary>
        private static JArray BuildCtrl(JObject item)
        {
            var result = new JArray();
            var text = BodyText(item);
            var nodes = Get(item, "modules", "module_dynamic", "desc", "rich_text_nodes") as JArray;
            if (nodes == null)
            {
                nodes = Get(item, "modules", "module_dynamic", "major", "opus", "summary", "rich_text_nodes") as JArray;
            }
            if (nodes == null || string.IsNullOrEmpty(text))
            {
                return result;
            }
            var cursor = 0;
            foreach (var token in nodes)
            {
                var node = token as JObject;
                if (node == null)
                {
                    continue;
                }
                var value = Str(node["text"]);
                if (string.IsNullOrEmpty(value))
                {
                    continue;
                }
                var index = text.IndexOf(value, cursor, StringComparison.Ordinal);
                if (index < 0)
                {
                    continue;
                }
                cursor = index + value.Length;
                var nodeType = Str(node["type"]);
                if (nodeType != "RICH_TEXT_NODE_TYPE_AT"
                    && nodeType != "RICH_TEXT_NODE_TYPE_WEB"
                    && nodeType != "RICH_TEXT_NODE_TYPE_LOTTERY")
                {
                    continue;
                }
                var data = Str(node["jump_url"]);
                if (string.IsNullOrEmpty(data))
                {
                    data = Str(node["rid"]);
                }
                result.Add(new JObject
                {
                    ["data"] = data,
                    ["length"] = value.Length,
                    ["location"] = index,
                    ["type"] = 1,
                    ["type_id"] = "",
                    ["prefix_icon"] = ""
                });
            }
            return result;
        }

        private static JObject BuildExtend(JObject item)
        {
            var ctrl = BuildCtrl(item);
            return new JObject
            {
                ["from"] = new JObject { ["from"] = "", ["emoji_type"] = 1 },
                ["ctrl"] = ctrl.Count == 0 ? null : ctrl,
                ["lott"] = null
            };
        }

        /// <summary>表情：[笑哭] 这类占位文本 → 图片。旧渲染层用 emoji_name 做替换。</summary>
        public static List<JObject> BuildEmojiDetails(JObject item)
        {
            var result = new List<JObject>();
            var nodes = Get(item, "modules", "module_dynamic", "desc", "rich_text_nodes") as JArray;
            if (nodes == null)
            {
                nodes = Get(item, "modules", "module_dynamic", "major", "opus", "summary", "rich_text_nodes") as JArray;
            }
            if (nodes == null)
            {
                return result;
            }
            foreach (var token in nodes)
            {
                var node = token as JObject;
                if (node == null || Str(node["type"]) != "RICH_TEXT_NODE_TYPE_EMOJI")
                {
                    continue;
                }
                var emoji = node["emoji"] as JObject;
                var name = Str(node["text"]);
                if (string.IsNullOrEmpty(name) && emoji != null)
                {
                    name = Str(emoji["text"]);
                }
                var url = emoji == null ? "" : Str(emoji["icon_url"]);
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url))
                {
                    continue;
                }
                result.Add(new JObject { ["emoji_name"] = name, ["text"] = name, ["url"] = url });
            }
            return result;
        }

        // ---------------- 类型映射 ----------------

        /// <summary>聚合流的类型字符串 → 旧 cards 的 desc.type。</summary>
        public static int LegacyType(JObject item)
        {
            var type = Str(item["type"]);
            switch (type)
            {
                case "DYNAMIC_TYPE_AV":
                case "DYNAMIC_TYPE_UGC_SEASON":
                    return 8;
                case "DYNAMIC_TYPE_DRAW":
                    return 2;
                case "DYNAMIC_TYPE_WORD":
                case "DYNAMIC_TYPE_COMMON_SQUARE":
                case "DYNAMIC_TYPE_COMMON_VERTICAL":
                case "DYNAMIC_TYPE_NONE":
                    return 4;
                case "DYNAMIC_TYPE_FORWARD":
                    return 1;
                case "DYNAMIC_TYPE_ARTICLE":
                    return 64;
                case "DYNAMIC_TYPE_PGC":
                    return 512;
                case "DYNAMIC_TYPE_MUSIC":
                    return 256;
                case "DYNAMIC_TYPE_LIVE_RCMD":
                case "DYNAMIC_TYPE_LIVE":
                    return 2048;
                default:
                    // 其余类型按正文卡处理：至少能读到作者、时间与文字
                    return 4;
            }
        }

        // ---------------- JSON 取值 ----------------

        private static JToken Get(JObject root, params string[] path)
        {
            JToken current = root;
            foreach (var key in path)
            {
                var obj = current as JObject;
                if (obj == null)
                {
                    return null;
                }
                current = obj[key];
                if (current == null)
                {
                    return null;
                }
            }
            return current;
        }

        private static string Str(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return "";
            }
            return token.Type == JTokenType.String ? token.Value<string>() : token.ToString();
        }

        private static long Long(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return 0;
            }
            if (token.Type == JTokenType.Integer)
            {
                return token.Value<long>();
            }
            var text = Str(token).Trim();
            long value;
            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }
            // 聚合流的播放/弹幕数常带“万/亿”
            if (text.EndsWith("万", StringComparison.Ordinal))
            {
                double wan;
                if (double.TryParse(text.Substring(0, text.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out wan))
                {
                    return (long)(wan * 10000);
                }
            }
            if (text.EndsWith("亿", StringComparison.Ordinal))
            {
                double yi;
                if (double.TryParse(text.Substring(0, text.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out yi))
                {
                    return (long)(yi * 100000000);
                }
            }
            double plain;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out plain))
            {
                return (long)plain;
            }
            return 0;
        }

        private static int Int(JToken token, int fallback)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return fallback;
            }
            return (int)Long(token);
        }

        /// <summary>"12:34" / "1:02:03" → 秒。</summary>
        private static long DurationSeconds(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }
            long total = 0;
            var parts = text.Split(':');
            foreach (var part in parts)
            {
                long value;
                if (!long.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                {
                    return 0;
                }
                total = total * 60 + value;
            }
            return total;
        }
    }
}
