namespace YoutubeOrBilibiliMP3Converter;

internal sealed class PlaylistSelection
{
    internal sealed record Row(string Group, PlaylistItem Item, string Number)
    {
        public bool Selected { get; set; }
        public string OutputTemplate => Number + " - %(title)s.%(ext)s";
    }

    public bool ChoosingLists { get; }
    public PlaylistSelection? Parent { get; }
    public Row[] Rows { get; }
    private const int PageSize = 12;
    public int Page { get; set; }
    public int PageCount => (Rows.Length + PageSize - 1) / PageSize;
    public IEnumerable<Row> VisibleRows => Rows.Skip(Page * PageSize).Take(PageSize);
    public void SelectFailed(IReadOnlySet<string> urls)
    {
        foreach (var row in Rows)
            row.Selected = urls.Contains(row.Item.Url);
        Page = Math.Max(0, Array.FindIndex(Rows, row => row.Selected)) / PageSize;
    }

    public int Skipped { get; }
    public int Duplicates { get; }
    public Row[] Selected => Rows.Where(row => row.Selected).ToArray();

    public PlaylistSelection(IReadOnlyList<PlaylistGroup> groups, bool choosingLists, PlaylistSelection? parent = null)
    {
        ChoosingLists = choosingLists;
        Parent = parent;
        Skipped = groups.Sum(group => group.Skipped);
        var items = groups.SelectMany(group => group.Items.Select(item => (group.Title, Item: item)))
            .DistinctBy(pair => pair.Item.Url, StringComparer.Ordinal).ToArray();
        Duplicates = groups.Sum(group => group.Items.Count) - items.Length;
        var digits = Math.Max(2, items.Length.ToString().Length);
        Rows = items.Select((pair, index) =>
            new Row(pair.Title, pair.Item, (index + 1).ToString("D" + digits))
            {
                // Opening a creator's index should never select their entire catalogue by default.
                Selected = !choosingLists || pair.Item.VideoCount == null
            }).ToArray();
    }
}
