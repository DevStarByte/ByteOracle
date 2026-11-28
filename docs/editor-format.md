# ByteOracle editor document format — version 1

Dossier and entity notes are stored as a JSON document (`ContentJson`) plus a plain-text
projection (`ContentText`) for full-text search.

```json
{
  "format": "byteoracle-doc",
  "version": 1,
  "blocks": [
    { "id": "019ac1f2e3d4", "type": "heading1", "content": [ { "type": "text", "text": "Overview" } ] },
    { "id": "019ac1f2e3d5", "type": "paragraph", "content": [
        { "type": "text", "text": "Met " },
        { "type": "mention", "objectId": "0193…", "label": "Jane Doe" },
        { "type": "text", "text": " at the harbour", "marks": [ { "type": "bold" } ] } ] },
    { "id": "019ac1f2e3d6", "type": "check", "indent": 1, "attrs": { "checked": "true" },
      "content": [ { "type": "text", "text": "Verify alibi" } ] },
    { "id": "019ac1f2e3d7", "type": "divider" }
  ]
}
```

## Blocks

Flat list; nesting of list items uses `indent` (0–8).

| type | attrs | content |
|---|---|---|
| `paragraph`, `heading1`–`heading3`, `quote` | – | inline |
| `bullet`, `numbered`, `check` | `checked` (check only) | inline |
| `code` | `language` | inline (text only) |
| `callout` | `tone` | inline |
| `divider` | – | none |
| `image` | `fileId` (vault file id), `caption` | none |
| `table` | `cells`: JSON array of rows, each an array of cell strings; the first row is the header | none |

## Inline nodes

- `text` — `text`, optional `marks`: `bold`, `italic`, `underline`, `strike`, `code`, `highlight`, `link` (`value` = URL)
- `mention` — `objectId` (GUID), `label` (title snapshot). From editor v2 each mention is mirrored as a "mentioned in" relationship.

## Compatibility rules

1. Unknown block types, attributes, inline types and marks are **preserved** on load and save.
2. `version` only increases for incompatible changes; additive changes keep version 1.
3. Empty or missing content is treated as an empty document.
