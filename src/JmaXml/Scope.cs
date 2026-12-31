namespace JmaXml;

internal struct Scope(int depth, bool empty, int line, int position, int siblingStart)
{
    public int Depth { get; } = depth;
    public bool Empty { get; } = empty;
    public int Line { get; } = line;
    public int Position { get; } = position;
    public bool Entered { get; set; }
    public int SiblingStart { get; } = siblingStart;
    public Dictionary<string, int>? Siblings { get; set; }
    public bool FromCursor { get; init; }
    public bool RevisitChild { get; set; }
}
