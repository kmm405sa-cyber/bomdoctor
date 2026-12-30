# bomdoctor (C# / .NET)

Detects invisible source-code killers across files or directories: **UTF-8/16/32 BOM** headers, **mixed CRLF/LF/CR** line endings, non-breaking spaces (`U+00A0`), zero-width chars (`U+200B..U+200D`), and **bidi Trojan Source** control characters (`U+202A..U+202E`, `U+2066..U+2069`) with exact line numbers.

![bomdoctor live demo](docs/demo.png)

## Tutorial

### 1. Scan a directory or single file
```bash
dotnet run -- path/to/src
dotnet run -- path/to/file.cs
```

### 2. Strip UTF-8 BOMs or output JSON
```bash
dotnet run -- path/to/src --strip-bom
dotnet run -- path/to/src --json
```

### Exit Codes
- `0`: No BOM, EOL, or invisible-character issues found
- `1`: One or more issues detected
- `2`: Target path not found

## Tests
```bash
dotnet run -- self-test
```

License: MIT (2026).
