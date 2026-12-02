# GUID Generator

The GUID Generator creates batches of globally unique identifiers and formats them for code, test data, or a database.

## When to use it

- Get one identifier for a constant, a record, or a configuration value.
- Produce many identifiers for test data.
- Choose identifiers that sort by creation time for database keys.

## Quick start

1. Choose a **Version**.
2. Enter a **Count**, from 1 to 10,000.
3. Select **Generate**.
4. Select **Copy**, or **Save** to write the batch to a file.

## Choose a version

| Version | How it is made | Choose it when |
| --- | --- | --- |
| **Version 4 · Random** | Random values | You need identifiers that reveal nothing and need not sort |
| **Version 7 · Timestamp** | The current time in milliseconds, followed by random values | You want identifiers that sort in the order they were created, such as database keys |

> A version 7 identifier contains its creation time. Do not use it where that time must stay private.

## Choose a format

| Format | Example |
| --- | --- |
| **Hyphenated (D)** | `f81d4fae-7dec-11d0-a765-00a0c91e6bf6` |
| **Compact (N)** | `f81d4fae7dec11d0a76500a0c91e6bf6` |
| **Braces (B)** | `{f81d4fae-7dec-11d0-a765-00a0c91e6bf6}` |
| **Parentheses (P)** | `(f81d4fae-7dec-11d0-a765-00a0c91e6bf6)` |
| **Hex fields (X)** | `{0xf81d4fae,0x7dec,0x11d0,{0xa7,0x65,0x00,0xa0,0xc9,0x1e,0x6b,0xf6}}` |

- **Layout** puts one identifier on each line, or writes the batch as a JSON array of strings.
- **Uppercase** shows the hexadecimal digits in capitals.

Changing the format, the layout, or the case reformats the identifiers you already have. Only **Generate** creates new ones.

## Copy and save

**Copy** and **Save** always use the whole batch, not only the part you can see. **Save** writes a UTF-8 text file.

## Limits

| Item | Limit |
| --- | --- |
| Identifiers in one batch | 10,000 |

## Privacy and safety

Identifiers are generated on your computer and are not stored. A batch is gone once you generate another or close Briareus.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| The count is refused | Enter a whole number from 1 to 10,000, without separators |
| The identifiers changed when I did not expect it | **Generate** always makes a new batch. Change **Format**, **Layout**, or **Uppercase** instead to keep the same identifiers |
