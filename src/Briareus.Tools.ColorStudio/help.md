# Color Studio

Color Studio helps you choose a color, convert it between notations, build a palette around it, and check whether text in one color is readable on another.

## When to use it

- Convert a color between HEX, RGB, HSL, OKLCH, and CMYK.
- Build a harmony or a set of tints and shades for a design.
- Check a text and background pair against the WCAG contrast levels.
- Produce a two-color CSS gradient.

## Quick start

1. Drag in the color wheel, or type a color into **Color input**.
2. Read the same color in every notation under **Active color**.
3. Select **Copy** beside the notation you want.

## Choose a color

- **The wheel.** Drag the outer ring to set the hue, and drag inside the square to set saturation and brightness.
- **The sliders.** **Hue**, **Saturation**, and **Value** set the same three properties precisely.
- **Color input.** Type a HEX code such as `#60C9B6`, a CSS color name, or an RGB, HSL, HSV, OKLCH, or CMYK value.
- **A swatch.** Select any swatch in a harmony, variation, or palette to make it the active color.

Colors are opaque. A value with transparency is not accepted.

## Copy a color

Each notation has its own **Copy** button: **HEX**, **RGB**, **HSL**, **OKLCH**, and **CMYK**. The first four are written as CSS.

> CMYK is an approximation calculated without a print profile. Ask your printer for exact values.

## Harmony and variations

On the **Harmony & variations** tab:

- **Harmony** builds related colors: complementary, analogous, triadic, split complementary, tetradic, or monochromatic.
- **Variations** shows tints, shades, or tones of the active color.
- **Copy CSS** copies the harmony as CSS custom properties.

## Explore palettes

On the **Explore palettes** tab:

1. Filter the **Palette library** by theme, or leave it showing all 15 palettes.
2. Choose a palette, or select **Shuffle** for another from the same theme.
3. Select a swatch to bring it into the editor, or copy the whole palette as CSS custom properties.

## Gradient and contrast

On the **Gradient & contrast** tab, the active color is **Foreground / start**. Type a second color in **Background / end**.

- **CSS gradient** shows a linear gradient between the two. Set its direction with **Angle**, then copy it.
- **Text contrast** shows sample text in the two colors and reports whether the pair meets WCAG AA and AAA for text.
- **Swap colors** exchanges the two.

## Keyboard shortcuts

With the focus on the color wheel:

| Key | What it does |
| --- | --- |
| `H`, then arrow keys | Adjusts the hue |
| `S`, then arrow keys | Adjusts the saturation |
| `V`, then arrow keys | Adjusts the brightness |

## Limits

| Item | Limit |
| --- | --- |
| Color input | 96 characters |
| Transparency | Not supported |

## Privacy and safety

Color Studio works entirely on your computer and stores nothing.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| A typed color is not accepted | Check the notation, for example `rgb(96 201 182)` or `hsl(169 49% 58%)`. Remove any transparency value |
| The pair does not meet AA or AAA | Make the two colors differ more in lightness. Darken one or lighten the other, and watch the result update |
| CMYK differs from your print software | The conversion uses no print profile and is approximate |
