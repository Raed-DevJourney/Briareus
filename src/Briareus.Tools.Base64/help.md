# Base64 Converter

The Base64 Converter turns text, images, and files into Base64, and turns Base64 back into text or a picture. Everything is converted on your computer.

## When to use it

- Embed a small image in HTML, CSS, or Markdown as a data URL.
- Read a Base64 value from a configuration file, a token, or an API response.
- Encode a file to paste into a text-only field.

## Quick start

1. Choose a tab for the direction you need, such as **Text to Base64**.
2. Type or paste into the input box.
3. Select **Convert**, or press `Ctrl+Enter`.
4. Select **Copy Base64** or **Save Base64**.

## The five conversions

| Tab | Input | Result |
| --- | --- | --- |
| **Text to Base64** | Text you type or paste | Base64 of the text's UTF-8 bytes |
| **Image to Base64** | An image file, or a picture on the clipboard | Base64 of the image |
| **Base64 to Text** | Base64 | The decoded bytes read as UTF-8 text |
| **Base64 to Image** | Base64, or a Base64 image data URL | A preview you can save |
| **File to Base64** | Any file | Base64 of the file's exact bytes |

- File and image choices convert as soon as you select them.
- In **Image to Base64**, select **Paste image** or press `Ctrl+V` to encode a picture from the clipboard. It is encoded as PNG.
- **Base64 to Image** recognizes PNG, JPEG, GIF, BMP, and TIFF.
- **Clear** empties the current tab.

## Large results

A long result is shown as a preview so the window stays responsive. **Copy** and **Save** always use the complete result, not the preview.

## Keyboard shortcuts

| Key | What it does |
| --- | --- |
| `Ctrl+Enter` | Converts the current input |
| `Ctrl+V` | In **Image to Base64**, encodes the picture on the clipboard |

## Limits

| Item | Limit |
| --- | --- |
| Source or decoded data | 16 MiB |
| Decoded image | 8,192 pixels on a side and 16 million pixels in total |

## Privacy and safety

- Nothing leaves your computer.
- A decoded image is only displayed. A file that is not a recognized image is rejected, not opened.
- Base64 is an encoding, not encryption. Anyone can decode it. Use **Hashing & Encryption** to protect data.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| The input is reported as not valid Base64 | Remove surrounding quotes or other text. For a data URL, keep the whole value including its `data:` prefix |
| Decoded text shows odd characters | The bytes are not UTF-8 text. They may be an image or a file: try **Base64 to Image** |
| The image preview stays empty | The data is not one of the supported image types |
| The file is refused | It is larger than 16 MiB |
