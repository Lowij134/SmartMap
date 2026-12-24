/* ============================================================================
 * [NOTE] Algorithm/CampusSearchIndex.cs - Bộ chỉ mục tìm kiếm đa đối tượng O(L)
 * - Gồm 3 lớp chính:
 *   1. VietnameseTextNormalizer: Chuẩn hóa chuỗi tiếng Việt không dấu (Normalize,
 *      Compact loại bỏ khoảng trắng/ký tự đặc biệt, Tokenize tách từ + bản dính liền).
 *   2. PrefixTrieIndex: Cây tiền tố (Prefix Trie) kết hợp Inverted Index lưu DocIds
 *      tại mỗi nút để tra cứu tiền tố trong O(L) (L = độ dài từ khóa).
 *   3. CampusSearchIndex: Lập chỉ mục tổng hợp 3 loại EntryKind (Location, Room,
 *      Department) từ dữ liệu bản đồ & tòa nhà.
 *      + Search(): Giao tập (AND) các token tiền tố -> fallback sang Compact prefix
 *        hoặc substring scan (hỗ trợ gõ dính như "e4101"). Trả về Locations,
 *        Rooms (max 10), Departments (max 8) cùng SearchIndexTelemetry đo thời gian.
 * ============================================================================ */
using System.Diagnostics;
using System.Globalization;
using System.Text;
using MapTesting.Models;

namespace MapTesting.Algorithm;

public sealed record RoomSearchHit(LocationItem Location, BuildingRoom Room);

public sealed record DeptSearchHit(LocationItem Location, BuildingDepartment Dept);

public sealed record SearchIndexTelemetry(
    string RawQuery,
    string NormalizedQuery,
    double QueryTimeMs,
    int IndexedTokenCount,
    int TrieNodeCount,
    int MatchedLocations,
    int MatchedRooms,
    int MatchedDepartments);

public sealed record CampusSearchQueryResult(
    IReadOnlyList<LocationItem> Locations,
    IReadOnlyList<RoomSearchHit> Rooms,
    IReadOnlyList<DeptSearchHit> Departments,
    SearchIndexTelemetry Telemetry);

/// <summary>
/// Chuẩn hóa tiếng Việt không dấu (tách dấu FormD, chuyển đ -> d) và tách từ khóa tìm kiếm.
/// </summary>
public static class VietnameseTextNormalizer
{
    private static readonly char[] TokenSeparators = [' ', '\t', '\r', '\n', '-', '_', '/', '\\', ',', '.', '(', ')', ':', ';'];

    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        var decomposed = input.Trim()
            .Replace('đ', 'd')
            .Replace('Đ', 'd')
            .Normalize(NormalizationForm.FormD);

        var sb = new StringBuilder(decomposed.Length);
        bool prevSpace = false;

        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;

            var lower = char.ToLowerInvariant(ch);
            if (char.IsWhiteSpace(lower))
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(lower);
                prevSpace = false;
            }
        }

        return sb.ToString().Trim().Normalize(NormalizationForm.FormC);
    }

    public static string Compact(string? normalizedOrRaw)
    {
        var norm = Normalize(normalizedOrRaw);
        if (norm.Length == 0) return string.Empty;

        var sb = new StringBuilder(norm.Length);
        foreach (var ch in norm)
        {
            if (char.IsLetterOrDigit(ch))
                sb.Append(ch);
        }
        return sb.ToString();
    }

    public static IReadOnlyList<string> Tokenize(string? normalized)
    {
        if (string.IsNullOrWhiteSpace(normalized)) return Array.Empty<string>();

        var parts = normalized.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return Array.Empty<string>();

        var result = new List<string>(parts.Length + 1);
        foreach (var p in parts)
        {
            if (!string.IsNullOrWhiteSpace(p))
                result.Add(p);
        }

        var compact = Compact(normalized);
        if (compact.Length > 0 && !result.Contains(compact, StringComparer.Ordinal))
            result.Add(compact);

        return result;
    }
}

/// <summary>
/// Prefix Trie + Inverted Index cho phép tìm kiếm theo tiền tố từ khóa không dấu trong O(L).
/// </summary>
public sealed class PrefixTrieIndex
{
    private sealed class TrieNode
    {
        public Dictionary<char, TrieNode> Children { get; } = new();
        public HashSet<int> DocIds { get; } = new();
    }

    private readonly TrieNode _root = new();
    private readonly Dictionary<string, HashSet<int>> _invertedIndex = new(StringComparer.Ordinal);

    public int NodeCount { get; private set; } = 1;
    public int TokenCount => _invertedIndex.Count;

    public void AddToken(string token, int docId)
    {
        if (string.IsNullOrEmpty(token)) return;

        if (!_invertedIndex.TryGetValue(token, out var exactSet))
        {
            exactSet = new HashSet<int>();
            _invertedIndex[token] = exactSet;
        }
        exactSet.Add(docId);

        var current = _root;
        foreach (var ch in token)
        {
            if (!current.Children.TryGetValue(ch, out var next))
            {
                next = new TrieNode();
                current.Children[ch] = next;
                NodeCount++;
            }
            next.DocIds.Add(docId);
            current = next;
        }
    }

    public IReadOnlySet<int> SearchPrefix(string prefix)
    {
        if (string.IsNullOrEmpty(prefix)) return new HashSet<int>();

        var current = _root;
        foreach (var ch in prefix)
        {
            if (!current.Children.TryGetValue(ch, out var next))
                return new HashSet<int>();
            current = next;
        }

        return current.DocIds;
    }
}

/// <summary>
/// Chỉ mục tìm kiếm tổng hợp (Địa điểm, Phòng học, Khoa/Đơn vị) dùng Prefix Trie + Inverted Index.
/// </summary>
public sealed class CampusSearchIndex
{
    private enum EntryKind { Location, Room, Department }

    private sealed record IndexedEntry(
        EntryKind Kind,
        int OrderIndex,
        string NormalizedFullText,
        string CompactFullText,
        LocationItem Location,
        BuildingRoom? Room,
        BuildingDepartment? Dept);

    private readonly List<IndexedEntry> _entries = new();
    private readonly PrefixTrieIndex _trie = new();
    private readonly IReadOnlyList<LocationItem> _allLocations;

    public int IndexedTokenCount => _trie.TokenCount;
    public int TrieNodeCount => _trie.NodeCount;

    public CampusSearchIndex(
        IReadOnlyList<LocationItem> locations,
        IReadOnlyDictionary<string, BuildingInfo> buildingsById,
        Func<string, string> categoryLabelResolver)
    {
        _allLocations = locations;

        for (int i = 0; i < locations.Count; i++)
        {
            var loc = locations[i];
            var catLabel = categoryLabelResolver(loc.Category);
            var rawParts = new List<string> { loc.Name, loc.Code, catLabel };

            if (buildingsById.TryGetValue(loc.Id, out var bInfo))
            {
                foreach (var dept in bInfo.Departments)
                {
                    rawParts.Add(dept.DepartmentName);
                    if (!string.IsNullOrWhiteSpace(dept.OfficeLocation))
                        rawParts.Add(dept.OfficeLocation);

                    IndexEntry(
                        EntryKind.Department,
                        _entries.Count,
                        $"{dept.DepartmentName} {dept.OfficeLocation} {loc.Name} {loc.Code}",
                        loc,
                        null,
                        dept);
                }

                foreach (var room in bInfo.Rooms.OrderBy(r => r.FloorNumber).ThenBy(r => r.RoomCode))
                {
                    rawParts.Add(room.RoomCode);
                    rawParts.Add(room.RoomName);
                    rawParts.Add(room.RoomType);

                    IndexEntry(
                        EntryKind.Room,
                        _entries.Count,
                        $"{room.RoomCode} {room.RoomName} {room.RoomType} tang {room.FloorNumber} {loc.Name} {loc.Code}",
                        loc,
                        room,
                        null);
                }
            }

            IndexEntry(
                EntryKind.Location,
                i,
                string.Join(' ', rawParts.Where(p => !string.IsNullOrWhiteSpace(p))),
                loc,
                null,
                null);
        }
    }

    private void IndexEntry(
        EntryKind kind,
        int orderIndex,
        string rawText,
        LocationItem loc,
        BuildingRoom? room,
        BuildingDepartment? dept)
    {
        var docId = _entries.Count;
        var norm = VietnameseTextNormalizer.Normalize(rawText);
        var compact = VietnameseTextNormalizer.Compact(norm);
        _entries.Add(new IndexedEntry(kind, orderIndex, norm, compact, loc, room, dept));

        foreach (var token in VietnameseTextNormalizer.Tokenize(norm))
        {
            _trie.AddToken(token, docId);
        }
    }

    public CampusSearchQueryResult Search(string? query, int maxRooms = 10, int maxDepts = 8)
    {
        var startTs = Stopwatch.GetTimestamp();
        var normQuery = VietnameseTextNormalizer.Normalize(query);

        if (string.IsNullOrEmpty(normQuery))
        {
            var emptyTelemetry = new SearchIndexTelemetry(
                query ?? string.Empty,
                normQuery,
                Stopwatch.GetElapsedTime(startTs).TotalMilliseconds,
                _trie.TokenCount,
                _trie.NodeCount,
                _allLocations.Count,
                0,
                0);
            return new CampusSearchQueryResult(_allLocations, Array.Empty<RoomSearchHit>(), Array.Empty<DeptSearchHit>(), emptyTelemetry);
        }

        var queryTokens = normQuery
            .Split([' ', '\t', '-', '_', '/', ',', '.'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        HashSet<int>? candidateIds = null;
        foreach (var token in queryTokens)
        {
            var matches = _trie.SearchPrefix(token);
            if (candidateIds is null)
            {
                candidateIds = new HashSet<int>(matches);
            }
            else
            {
                candidateIds.IntersectWith(matches);
            }

            if (candidateIds.Count == 0) break;
        }

        // Dự phòng cho trường hợp gõ chuỗi dính liền không dấu (VD: "e4101") hoặc cắt giữa từ
        if (candidateIds is null || candidateIds.Count == 0)
        {
            var compactQuery = VietnameseTextNormalizer.Compact(normQuery);
            candidateIds = new HashSet<int>();
            if (compactQuery.Length > 0)
            {
                var compactMatches = _trie.SearchPrefix(compactQuery);
                if (compactMatches.Count > 0)
                {
                    candidateIds.UnionWith(compactMatches);
                }
                else
                {
                    for (int docId = 0; docId < _entries.Count; docId++)
                    {
                        var entry = _entries[docId];
                        if (entry.NormalizedFullText.Contains(normQuery, StringComparison.Ordinal)
                            || entry.CompactFullText.Contains(compactQuery, StringComparison.Ordinal))
                        {
                            candidateIds.Add(docId);
                        }
                    }
                }
            }
        }

        var matchedLocations = new List<LocationItem>();
        var seenLocIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var matchedRooms = new List<RoomSearchHit>(maxRooms);
        var matchedDepts = new List<DeptSearchHit>(maxDepts);

        foreach (var docId in candidateIds.OrderBy(id => _entries[id].OrderIndex))
        {
            var entry = _entries[docId];
            switch (entry.Kind)
            {
                case EntryKind.Location:
                    if (seenLocIds.Add(entry.Location.Id))
                        matchedLocations.Add(entry.Location);
                    break;
                case EntryKind.Room when entry.Room is not null && matchedRooms.Count < maxRooms:
                    matchedRooms.Add(new RoomSearchHit(entry.Location, entry.Room));
                    break;
                case EntryKind.Department when entry.Dept is not null && matchedDepts.Count < maxDepts:
                    matchedDepts.Add(new DeptSearchHit(entry.Location, entry.Dept));
                    break;
            }
        }

        var elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
        var telemetry = new SearchIndexTelemetry(
            query ?? string.Empty,
            normQuery,
            elapsedMs,
            _trie.TokenCount,
            _trie.NodeCount,
            matchedLocations.Count,
            matchedRooms.Count,
            matchedDepts.Count);

        return new CampusSearchQueryResult(matchedLocations, matchedRooms, matchedDepts, telemetry);
    }
}
