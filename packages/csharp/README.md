# GSD for C# / Unity

A reader for [GSD](../../README.md). `Gsd.Parse(text)` gives you the same tree a JSON reader would.
No dependencies; the sources compile as **C# 9 against .NET Standard 2.1**, so Unity (2021.3+) builds them as-is.

```csharp
using GsdFormat;

object tree = Gsd.Parse(File.ReadAllText("monsters.gsd"));
var root = (Dictionary<string, object>)tree;
foreach (Dictionary<string, object> m in (List<object>)root["monsters"])
{
    var stats = (Dictionary<string, object>)m["stats"];
    long hp = (long)stats["hp"];
    double speed = Convert.ToDouble(stats["speed"]); // a num column holding 2 reads as long 2
}
```

## API

| Member | What it does |
|---|---|
| `Gsd.Parse(string text)` → `object` | Reads a whole file. Throws `GsdException` on bad input. An empty file gives an empty object. |
| `Gsd.TryParse(string text, out object value, out GsdException error)` → `bool` | Same, without throwing. |
| `Gsd.ToJson(object tree, bool indent = false)` → `string` | JSON text of a tree, for debugging and tests. Keys keep tree order; numbers are written like JS `String(n)`. Not guaranteed byte-identical to the TS writer. |
| `GsdException` | `Line` (1-based), `Column` (1-based UTF-16 index, 0 if unknown), `Reason` (the Korean message alone). `Message` is `줄 N:칸 C — reason`. |

The namespace is `GsdFormat`, not `Gsd`: a namespace named `Gsd` would hide the `Gsd` class, and `Gsd.Parse` would not compile in user code.

### The tree

| JSON | C# |
|---|---|
| object | `Dictionary<string, object>` — keys in the order they appear in the file |
| array | `List<object>` |
| string | `string` |
| number | `long` if the value is an integer within ±(2^53-1), otherwise `double` |
| `true` / `false` | `bool` |
| `null` | `null` |

Numbers follow the JS reading, like the Rust reader: `1.0` and `1e3` in a `num` or `any` cell read as `long` 1 and 1000, so the tree matches what the TypeScript implementation (and therefore the fixtures' JSON) gives. `int` cells outside ±(2^53-1) are errors.

Key order: the reader only ever adds keys, and `Dictionary` enumerates in insertion order as long as nothing is removed (true on Mono, IL2CPP and CoreCLR). If you remove keys and add new ones, order is no longer guaranteed.

`@enum`, `@ref` and `@doc` are checked for syntax and duplicates, then dropped — the tree is all you get, as with the Rust and Lua readers. There is no writer; the canonical writer lives in [`@gsd/core`](../core).

## Install in Unity

Package name `com.ljs0218.gsd`, one runtime assembly `Gsd` (`noEngineReferences`, auto-referenced).

- **Local clone** — in `Packages/manifest.json`:
  ```json
  "com.ljs0218.gsd": "file:/path/to/gsd/packages/csharp"
  ```
  Unity writes `.meta` files next to the sources the first time; they are not committed in this repo.
- **Git URL** — `https://github.com/ljs0218/gsd.git?path=packages/csharp`. Git packages are immutable, and Unity skips files that have no `.meta`, so this needs the `.meta` files committed first (not done yet).
- **Copy** — drop `Runtime/` into `Assets/`; the asmdef keeps it in its own assembly.

## Tests

From the repository root:

```sh
dotnet build "packages/csharp/Dotnet~"          # the library as netstandard2.1 / C# 9
dotnet run --project "packages/csharp/Tests~"   # every fixture + examples/
```

The runner parses each `fixtures/*.gsd` and compares it with the `.json` next to it (value types, values and key order), checks that every `*.bad.gsd` throws on the line in its `.bad.line`, and parses every file in `examples/`. The `~` folders are ignored by Unity, so their `bin/` and `obj/` never reach the package.
