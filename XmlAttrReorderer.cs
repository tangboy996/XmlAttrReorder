using System;
using System.Collections.Generic;
using System.Text;

namespace XmlAttrReorder
{
    /// <summary>
    /// XML 属性顺序重排引擎。
    /// 核心思路：按纯文本扫描，不经过 XmlDocument 序列化——后者会改变引号、空白、
    /// 换行、自闭合写法等，无法满足"只改顺序、其它原样"的要求。
    ///
    /// 每个开始标签被拆成：标签名 + N 个"属性槽位" + 结尾(> 或 />)。
    /// 每个槽位 = [前导空白] + [属性本体(name="value")]。
    /// 重排时只交换属性本体的次序，前导空白留在原槽位不动——这样缩进、空格、换行
    /// 全部保持原样，改变的只有属性的先后次序。
    /// </summary>
    public static class XmlAttrReorderer
    {
        public class Result
        {
            public string Output;
            public int TagsScanned;
            public int TagsReordered;
            public int TagsNoTemplate;
            public List<string> Warnings = new List<string>();
        }

        /// <summary>
        /// 从模板 XML 文本中提取"标签名 → 属性顺序列表"。
        /// 同名标签出现多种属性形态（如 commpara 的 ITEM：id/value/desc、id/value/doName/desc、
        /// id/value/ld/ln/desc、chnl/id/prompt/val 等）时合并为一个统一顺序：
        /// 骨架取首次出现的顺序；后续形态的新属性中，ld/ln/doName 固定插到 desc 之前
        /// （相互按 ld→ln→doName），其余按首次出现先后追加到尾部。
        /// </summary>
        public static Dictionary<string, List<string>> ParseTemplate(string templateText)
        {
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var seen = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            int i = 0;
            while (i < templateText.Length)
            {
                if (templateText[i] != '<') { i++; continue; }
                int end = FindTagEnd(templateText, i);
                if (end < 0) break;

                StartTag tag = ParseStartTag(templateText, i, end);
                if (tag != null && tag.Name.Length > 0 && tag.Attrs.Count > 0)
                {
                    HashSet<string> tagSeen;
                    if (!map.TryGetValue(tag.Name, out List<string> order))
                    {
                        // 首次出现：骨架
                        order = new List<string>();
                        tagSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        map[tag.Name] = order;
                        seen[tag.Name] = tagSeen;
                        foreach (Attr a in tag.Attrs)
                        {
                            order.Add(a.Name);
                            tagSeen.Add(LocalName(a.Name));
                        }
                    }
                    else
                    {
                        // 后续形态：新属性合并
                        tagSeen = seen[tag.Name];
                        foreach (Attr a in tag.Attrs)
                        {
                            string localName = LocalName(a.Name);
                            if (tagSeen.Contains(localName)) continue;
                            tagSeen.Add(localName);
                            int prio = PinnedPriority(localName);
                            if (prio >= 0)
                                InsertPinned(order, localName, prio);   // ld/ln/doName 固定到 desc 前
                            else
                                order.Add(a.Name);                      // 其它追加尾部
                        }
                    }
                }
                i = end + 1;
            }
            return map;
        }

        /// <summary>ld/ln/doName 的固定优先序：同时存在时按 ld→ln→doName；其它属性返回 -1。</summary>
        private static int PinnedPriority(string localName)
        {
            if (string.Equals(localName, "ld", StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(localName, "ln", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(localName, "doName", StringComparison.OrdinalIgnoreCase)) return 2;
            return -1;
        }

        /// <summary>
        /// 把锚定属性插到首个 desc 之前，且保持锚定组内按固定优先序升序
        /// （无论出现先后，组内顺序恒为 ld→ln→doName）；顺序表里没有 desc 时追加尾部。
        /// </summary>
        private static void InsertPinned(List<string> order, string name, int prio)
        {
            int descIdx = -1;
            for (int k = 0; k < order.Count; k++)
                if (string.Equals(LocalName(order[k]), "desc", StringComparison.OrdinalIgnoreCase))
                { descIdx = k; break; }
            if (descIdx < 0) { order.Add(name); return; }

            int at = descIdx;
            for (int k = 0; k < descIdx; k++)
            {
                int p = PinnedPriority(LocalName(order[k]));
                if (p >= prio) { at = k; break; }
            }
            order.Insert(at, name);
        }

        private static bool IsCommentStart(string s, int i)
        {
            return i + 3 < s.Length && s[i + 1] == '!' && s[i + 2] == '-' && s[i + 3] == '-';
        }

        /// <summary>
        /// 重排一条注释（[regionStart, regionEnd)）内部的标签：
        /// 注释里紧跟 &lt;!-- 的标签按模板侧同样的拼名规则记录（如 --&lt;ITEM），
        /// 用该名字查模板规则，命中则重排属性（空白槽位逻辑不变），未命中原样保留。
        /// </summary>
        private static void ReorderCommentRegion(StringBuilder sb, string src, int regionStart, int regionEnd,
                                                 Dictionary<string, List<string>> template, Result result,
                                                 ref int lastCopy)
        {
            int i = regionStart;
            while (i < regionEnd)
            {
                if (src[i] != '<') { i++; continue; }

                int tagEnd = FindTagEnd(src, i);
                if (tagEnd < 0 || tagEnd >= regionEnd)
                    break;   // 注释内剩余部分没有完整标签：原样保留

                StartTag tag = ParseStartTag(src, i, tagEnd);
                if (tag != null && tag.Name.Length > 0 && tag.Attrs.Count > 0
                    && template.ContainsKey(tag.Name))
                {
                    result.TagsScanned++;

                    if (lastCopy < i) sb.Append(src, lastCopy, i - lastCopy);

                    List<string> order = template[tag.Name];
                    List<Attr> reordered = ApplyOrder(tag.Attrs, order);
                    if (!SameOrder(tag.Attrs, reordered))
                    {
                        result.TagsReordered++;
                        AppendTag(sb, src, tag, reordered);
                    }
                    else
                    {
                        sb.Append(src, i, tagEnd - i + 1);
                    }
                    lastCopy = tagEnd + 1;
                }

                i = tagEnd + 1;
            }
        }

        /// <summary>把 sourceText 的属性按 template 顺序重排。</summary>
        public static Result Reorder(string sourceText, Dictionary<string, List<string>> template)
        {
            var result = new Result();
            var sb = new StringBuilder(sourceText.Length + 256);
            int i = 0;
            int lastCopy = 0;

            while (i < sourceText.Length)
            {
                if (sourceText[i] != '<') { i++; continue; }

                // CDATA / 处理指令 / DOCTYPE / 结束标签：整体原样跳过；
                // 注释（<!-- -->）：内部标签照样按模板规则重排（拼名规则与模板侧一致）
                if (IsSpecialConstruct(sourceText, i))
                {
                    if (IsCommentStart(sourceText, i))
                    {
                        int close = sourceText.IndexOf("-->", i + 4, StringComparison.Ordinal);
                        int regionEnd = close >= 0 ? close + 3 : sourceText.Length;
                        ReorderCommentRegion(sb, sourceText, i, regionEnd, template, result, ref lastCopy);
                        i = regionEnd;
                        continue;
                    }

                    int specEnd = FindSpecialEnd(sourceText, i);
                    if (specEnd < 0) break;
                    i = specEnd + 1;
                    continue;
                }

                int end = FindTagEnd(sourceText, i);
                if (end < 0) break;

                StartTag tag = ParseStartTag(sourceText, i, end);
                if (tag != null && tag.Name.Length > 0 && tag.Attrs.Count > 0)
                {
                    result.TagsScanned++;

                    if (lastCopy < i) sb.Append(sourceText, lastCopy, i - lastCopy);

                    if (template.ContainsKey(tag.Name))
                    {
                        List<string> order = template[tag.Name];
                        List<Attr> reordered = ApplyOrder(tag.Attrs, order);
                        if (!SameOrder(tag.Attrs, reordered))
                        {
                            result.TagsReordered++;
                            AppendTag(sb, sourceText, tag, reordered);
                        }
                        else
                        {
                            sb.Append(sourceText, i, end - i + 1);
                        }
                    }
                    else
                    {
                        result.TagsNoTemplate++;
                        sb.Append(sourceText, i, end - i + 1);
                    }

                    lastCopy = end + 1;
                }

                i = end + 1;
            }

            if (lastCopy < sourceText.Length)
                sb.Append(sourceText, lastCopy, sourceText.Length - lastCopy);

            result.Output = sb.ToString();
            return result;
        }

        /// <summary>
        /// 按模板顺序排列属性。匹配规则：先精确匹配属性名；找不到时再尝试去掉命名空间前缀匹配
        /// （如模板写 name，目标写 ns:name 也能匹配）。模板未列出的属性保持原相对顺序放后面。
        /// </summary>
        private static List<Attr> ApplyOrder(List<Attr> attrs, List<string> order)
        {
            var result = new List<Attr>();
            var used = new bool[attrs.Count];

            foreach (string name in order)
            {
                // 第一轮：精确匹配
                for (int k = 0; k < attrs.Count; k++)
                    if (!used[k] && string.Equals(attrs[k].Name, name, StringComparison.OrdinalIgnoreCase))
                    { result.Add(attrs[k]); used[k] = true; }

                // 第二轮：去掉命名空间前缀后匹配
                for (int k = 0; k < attrs.Count; k++)
                    if (!used[k] && string.Equals(LocalName(attrs[k].Name), name, StringComparison.OrdinalIgnoreCase))
                    { result.Add(attrs[k]); used[k] = true; }
            }
            for (int k = 0; k < attrs.Count; k++)
                if (!used[k]) result.Add(attrs[k]);

            return result;
        }

        private static string LocalName(string name)
        {
            int colon = name.IndexOf(':');
            return colon >= 0 && colon + 1 < name.Length ? name.Substring(colon + 1) : name;
        }

        private static bool SameOrder(List<Attr> a, List<Attr> b)
        {
            if (a.Count != b.Count) return false;
            for (int k = 0; k < a.Count; k++)
                if (!ReferenceEquals(a[k], b[k])) return false;
            return true;
        }

        /// <summary>
        /// 输出一个开始标签：按槽位依次写"原槽位的前导空白 + 新属性的本体"。
        /// 空白留在原槽位，不随属性移动，因此缩进/空格/换行完全保持原样。
        /// </summary>
        private static void AppendTag(StringBuilder sb, string src, StartTag tag, List<Attr> attrs)
        {
            sb.Append(src, tag.TagStart, tag.NameEnd - tag.TagStart); // "<" + 标签名
            for (int k = 0; k < attrs.Count; k++)
            {
                Attr slot = tag.Attrs[k];       // 原槽位：提供空白
                Attr body = attrs[k];           // 新属性：提供本体
                sb.Append(src, slot.WsStart, slot.WsEnd - slot.WsStart);
                sb.Append(src, body.BodyStart, body.BodyEnd - body.BodyStart);
            }
            sb.Append(src, tag.EndStart, tag.End - tag.EndStart + 1); // ">"/"/>"
        }

        // ---- 文本扫描辅助 ----

        private static bool IsSpecialConstruct(string s, int i)
        {
            if (i + 1 >= s.Length) return false;
            if (s[i + 1] == '/') return true;
            if (s[i + 1] == '?') return true;
            if (s[i + 1] == '!') return true;
            return false;
        }

        private static int FindSpecialEnd(string s, int i)
        {
            if (i + 3 < s.Length && s[i + 1] == '!' && s[i + 2] == '-' && s[i + 3] == '-')
            {
                int p = s.IndexOf("-->", i + 4, StringComparison.Ordinal);
                return p >= 0 ? p + 2 : -1;
            }
            if (i + 8 < s.Length && s[i + 1] == '!' && string.CompareOrdinal(s, i + 2, "[CDATA[", 0, 7) == 0)
            {
                int p = s.IndexOf("]]>", i + 9, StringComparison.Ordinal);
                return p >= 0 ? p + 2 : -1;
            }
            if (s[i + 1] == '?')
            {
                int p = s.IndexOf("?>", i + 2, StringComparison.Ordinal);
                return p >= 0 ? p + 1 : -1;
            }
            int j = i + 2;
            int bracket = 0;
            while (j < s.Length)
            {
                char c = s[j];
                if (c == '[') bracket++;
                else if (c == ']') bracket--;
                else if (c == '>' && bracket == 0) return j;
                j++;
            }
            return -1;
        }

        /// <summary>找到标签的 '>' 下标，跳过引号内的 '>'。</summary>
        private static int FindTagEnd(string s, int i)
        {
            char quote = '\0';
            for (int j = i + 1; j < s.Length; j++)
            {
                char c = s[j];
                if (quote != '\0')
                {
                    if (c == quote) quote = '\0';
                }
                else if (c == '"' || c == '\'') quote = c;
                else if (c == '>') return j;
            }
            return -1;
        }

        private class Attr
        {
            public string Name;
            public int WsStart;    // 前导空白起点
            public int WsEnd;      // 前导空白终点 = 属性本体起点
            public int BodyStart;  // 属性本体起点
            public int BodyEnd;    // 属性本体终点
        }

        private class StartTag
        {
            public int TagStart;
            public int NameEnd;
            public int EndStart;
            public int End;
            public string Name;
            public List<Attr> Attrs = new List<Attr>();
        }

        private static StartTag ParseStartTag(string s, int tagStart, int end)
        {
            var tag = new StartTag { TagStart = tagStart, End = end };

            int p = tagStart + 1;
            int nameStart = p;
            while (p < end && !char.IsWhiteSpace(s[p]) && s[p] != '/' && s[p] != '>') p++;
            tag.NameEnd = p;
            tag.Name = s.Substring(nameStart, p - nameStart);

            while (p < end)
            {
                int wsStart = p;
                while (p < end && char.IsWhiteSpace(s[p])) p++;
                if (p >= end) break;
                if (s[p] == '/') break;

                int bodyStart = p;
                int nameBeg = p;
                while (p < end && !char.IsWhiteSpace(s[p]) && s[p] != '=' && s[p] != '/' && s[p] != '>') p++;
                if (p == nameBeg) { p++; continue; }
                string attrName = s.Substring(nameBeg, p - nameBeg);

                int q = p;
                while (q < end && char.IsWhiteSpace(s[q])) q++;
                if (q < end && s[q] == '=')
                {
                    q++;
                    while (q < end && char.IsWhiteSpace(s[q])) q++;
                    if (q < end && (s[q] == '"' || s[q] == '\''))
                    {
                        char quote = s[q++];
                        while (q < end && s[q] != quote) q++;
                        if (q < end) q++;
                    }
                    else
                    {
                        while (q < end && !char.IsWhiteSpace(s[q]) && s[q] != '>') q++;
                    }
                    p = q;
                }
                else
                {
                    p = nameBeg + attrName.Length;
                }

                tag.Attrs.Add(new Attr
                {
                    Name = attrName,
                    WsStart = wsStart,
                    WsEnd = bodyStart,
                    BodyStart = bodyStart,
                    BodyEnd = p
                });
            }

            tag.EndStart = tag.Attrs.Count > 0 ? tag.Attrs[tag.Attrs.Count - 1].BodyEnd : tag.NameEnd;
            return tag;
        }
    }
}
