namespace EazyHost.DbMigrator;

public static class TableDependencySorter
{
    /// <summary>
    /// Orders tables so referenced parent tables appear before dependent child tables.
    /// Cyclic dependencies (if any) are appended deterministically at the end.
    /// </summary>
    public static IReadOnlyList<string> SortParentsFirst(
        IEnumerable<string> tables,
        IEnumerable<(string ChildTable, string ParentTable)> foreignKeys)
    {
        var tableList = tables.Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal).ToList();
        var tableSet = new HashSet<string>(tableList, StringComparer.Ordinal);

        var parentsByChild = tableList.ToDictionary(t => t, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        var childrenByParent = tableList.ToDictionary(t => t, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);

        foreach (var (child, parent) in foreignKeys)
        {
            if (string.Equals(child, parent, StringComparison.Ordinal))
                continue;
            if (!tableSet.Contains(child) || !tableSet.Contains(parent))
                continue;

            if (parentsByChild[child].Add(parent))
                childrenByParent[parent].Add(child);
        }

        var ready = new SortedSet<string>(
            tableList.Where(t => parentsByChild[t].Count == 0),
            StringComparer.Ordinal);

        var ordered = new List<string>(tableList.Count);
        while (ready.Count > 0)
        {
            var next = ready.Min!;
            ready.Remove(next);
            ordered.Add(next);

            foreach (var child in childrenByParent[next])
            {
                parentsByChild[child].Remove(next);
                if (parentsByChild[child].Count == 0)
                    ready.Add(child);
            }
        }

        // Append any remaining tables involved in FK cycles in deterministic order.
        if (ordered.Count < tableList.Count)
        {
            var emitted = new HashSet<string>(ordered, StringComparer.Ordinal);
            foreach (var t in tableList)
            {
                if (!emitted.Contains(t))
                    ordered.Add(t);
            }
        }

        return ordered;
    }
}
