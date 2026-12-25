using System.Reflection;
using System.Runtime.InteropServices;

/// <summary>
/// What holds the memory under a root: walks every field reachable from it and totals arrays by the field that holds them
/// (arrays of arrays and collections count under their owner), and objects by type (an estimate: header plus fields).
/// Slow on big worlds (every object once); for finding where memory goes, not for timing.
/// </summary>
internal static class HeapWalk
{
    public static void Print(object root, string rootName, int top = 25)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var owners = new Dictionary<string, long>();
        var types = new Dictionary<Type, (long N, long Bytes)>();
        var sizes = new Dictionary<Type, long>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(object Obj, string Path)>();
        stack.Push((root, rootName));
        static long ArrayBytes(Array a)
        {
            var et = a.GetType().GetElementType()!;
            if (et.IsPrimitive) return Buffer.ByteLength(a);
            if (et.IsEnum) return a.LongLength * Marshal.SizeOf(Enum.GetUnderlyingType(et));
            if (et.IsValueType) { try { return a.LongLength * Marshal.SizeOf(et); } catch { return a.LongLength * 16; } }
            return a.LongLength * 8;
        }
        long ObjectBytes(Type t)
        {
            if (sizes.TryGetValue(t, out long s)) return s;
            s = 16;
            for (var u = t; u != null && u != typeof(object); u = u.BaseType)
                foreach (var f in u.GetFields(flags))
                {
                    if (f.IsStatic) continue;
                    var ft = f.FieldType;
                    s += !ft.IsValueType ? 8 : ft.IsEnum ? Marshal.SizeOf(Enum.GetUnderlyingType(ft)) : ft == typeof(bool) ? 1 : ft == typeof(char) ? 2 : ft.IsPrimitive ? Marshal.SizeOf(ft) : 16;
                }
            s = (s + 7) & ~7L;
            sizes[t] = s;
            return s;
        }
        long total = 0;
        while (stack.Count > 0)
        {
            var (obj, path) = stack.Pop();
            if (!seen.Add(obj)) continue;
            var type = obj.GetType();
            if (obj is Array arr)
            {
                long b = ArrayBytes(arr) + 24;
                total += b;
                owners[path] = owners.GetValueOrDefault(path) + b;
                var et = type.GetElementType()!;
                if (!et.IsPrimitive && !et.IsEnum)
                    foreach (var item in arr)
                        if (item != null && !item.GetType().IsPrimitive && item is not string) stack.Push((item, path));
                continue;
            }
            if (type.IsPrimitive || obj is string || obj is Delegate || type.Namespace?.StartsWith("System.Threading") == true || obj is Type || obj is MemberInfo) continue;
            long ob = ObjectBytes(type);
            total += ob;
            var tv = types.GetValueOrDefault(type);
            types[type] = (tv.N + 1, tv.Bytes + ob);
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(flags))
                {
                    if (f.IsStatic || f.FieldType.IsPrimitive || f.FieldType.IsEnum) continue;
                    object? v;
                    try { v = f.GetValue(obj); } catch { continue; }
                    if (v == null || v is string || v is Pointer) continue;
                    bool inner = t.Namespace?.StartsWith("System.Collections") == true;
                    string name = f.Name.Replace("<", "").Replace(">k__BackingField", "");
                    stack.Push((v, inner ? path : (path.Length > 70 ? path[..70] : path) + "." + name));
                }
        }
        static string MB(long b) => $"{b / 1048576.0:0} MB";
        Console.WriteLine($"  reachable from {rootName}: ~{MB(total)}; arrays by holder:");
        foreach (var (path, bytes) in owners.OrderByDescending(kv => kv.Value).Take(top))
            Console.WriteLine($"    {MB(bytes),8}  {path}");
        Console.WriteLine("  objects by type (estimated):");
        foreach (var (t, v) in types.OrderByDescending(kv => kv.Value.Bytes).Take(12))
            Console.WriteLine($"    {MB(v.Bytes),8}  {v.N,10} x {t.Name}");
    }
}
