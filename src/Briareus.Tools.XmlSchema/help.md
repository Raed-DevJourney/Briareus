# XML Schema

XML Schema is an XML editor with two companions: it infers an XSD schema from the XML you are editing, and it validates that XML against a schema you supply.

## When to use it

- Produce a first XSD for an XML format that has none.
- Check that an XML document obeys an existing XSD.
- Find the line and column of a mistake in XML or in an XSD.

## Quick start

1. Type or paste XML into **XML source**, or select **Open XML**.
2. Read the schema that appears under **Generated XSD**.
3. Select **Save XSD** to keep it.

To check XML against a schema instead, open **Validate against XSD**, load the schema with **Open XSD**, and select **Validate XML**.

## Edit XML

- The editor checks the XML as you type and shows the caret position as line and column.
- **New**, **Open XML**, **Save XML**, and **Save as** manage the document.
- `Ctrl+F` finds text.
- If the XML is not well formed, the first problem is reported with its position. Press `F8` to go to it.

## Generated XSD

The schema is inferred from your XML and updates automatically. It is read-only.

- If your XML uses more than one namespace, there is one schema per namespace. Choose which to view in the list above the schema.
- **Save XSD** saves the schema shown, or exports the whole set so the files refer to each other correctly.

> An inferred schema fits the sample closely. It may choose a type that is too narrow, such as a small number type for a value that happened to be small, and it cannot know what is optional. Review and adjust it before you use it as a contract.

## Validate against XSD

1. Open the **Validate against XSD** tab.
2. Supply the schema in one of three ways:
   select **Open XSD** and choose the file or files; paste XSD into the editor; or select **Use generated XSD** to start from the inferred schema.
3. Select **Validate XML**, or press `Ctrl+Enter`.
4. Read the issues listed below. Each gives its source, line, column, and message.
5. Select an issue and press `Enter`, or double-click it, to go to that place. **Go to issue** and `F8` do the same for the selected or first issue.

- The validation schema is editable. **Save XSD copy** saves the one you are viewing.
- When a schema imports other namespaces, open all the files together in one selection. Briareus links them by namespace.
- Attributes of the reserved `xml` namespace, such as `xml:lang` and `xml:space`, are understood without a schema file for them.

## Keyboard shortcuts

| Key | What it does |
| --- | --- |
| `Ctrl+O` | Opens an XML file |
| `Ctrl+S` | Saves the XML |
| `Ctrl+Shift+S` | Saves the XML under another name |
| `Ctrl+F` | Finds text in the XML |
| `Ctrl+Enter` | Validates the XML against the loaded schema |
| `F8` | Goes to the selected or first issue |
| `Enter` on an issue | Goes to that issue |

## Limits

| Item | Limit |
| --- | --- |
| XML or XSD document | 2,000,000 characters |
| Schemas in one validation | 16, one per namespace |
| Nesting depth | 128 levels |
| Issues listed | 50. Fix those and validate again to see more |
| Schema language | XSD 1.0 |

## Privacy and safety

- Validation runs on your computer. Briareus never downloads a schema, even when one names a web address.
- Document type definitions are turned off, which protects against a class of malicious XML.
- Briareus asks before closing if the XML or a validation schema has unsaved changes.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| "DTD is prohibited" or a similar message | Remove the `DOCTYPE` declaration from the document |
| "Open an XSD for the imported namespace" | The schema imports a namespace you have not supplied. Open all the schema files together |
| "XSD include and redefine are unsupported" | Combine the included files into one schema per namespace |
| "The loaded schemas do not declare the root element" | The schema is for a different document, or the XML's namespace does not match the schema's target namespace |
| "Supply one XSD per target namespace" | Two of the loaded files declare the same namespace. Combine them |
| No schema is generated | The XML is not well formed. Press `F8` to go to the problem |
