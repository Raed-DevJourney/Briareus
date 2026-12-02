# Keyboard and accessibility

Every command in Briareus can be reached from the keyboard. This page lists the keys that work everywhere and describes how Briareus works with Windows accessibility settings and screen readers. Keys that belong to one tool are listed in that tool's guide.

## Keys that work everywhere

| Key | What it does |
| --- | --- |
| `F1` | Opens the guide for the tool you are using |
| `Tab` and `Shift+Tab` | Move forward and back between controls |
| Arrow keys | Move within a list, a group of tabs, a slider, or a drop-down list |
| `Space` | Presses the focused button or changes the focused check box |
| `Enter` | Presses the default button, or opens the selected item in a results list |
| `Alt` + underlined letter | Presses the button or moves to the field with that letter. Hold `Alt` to show the underlines |
| `Esc` | Closes the guide window or a dialog |

## Moving between tools

1. Press `Tab` until the focus is in **Installed tools**.
2. Use the up and down arrow keys to select a tool. Its workspace opens at once.
3. Press `Tab` to move into the workspace.

## Working in code editors

The JSON, C#, XML, YAML, HTML, CSS, and script editors keep `Tab` for indentation.

- Press `Ctrl+Tab` to move the focus out of an editor to the next control.
- Press `Ctrl+Shift+Tab` to move out backward where the tool supports it.
- Press `Ctrl+F` to find text in the editors that offer search.

## In the guide window

| Key | What it does |
| --- | --- |
| `Ctrl+F` | Moves to **Search the guide** and selects its text |
| Up and down arrows | Move between topics when the topic list has the focus |
| `Alt+J` | Moves to **Jump to section** |
| `Ctrl+C` | Copies the text you have selected in the guide |
| `Esc` | Closes the guide and leaves your tools open |

Search matches topics containing **all** the words you type, even when the words are not next to each other. Use the taskbar or `Alt+Tab` to switch between the guide and Briareus; the guide can stay open behind your workspace. In **Jump to section**, the up and down arrows move between sections without requiring you to open the list first.

## Tooltips and built-in help

- Rest the pointer on any button, field, list, or tab to read what it does.
- Expand **Workflow help** at the top of a workspace for a short summary of that tool's steps.
- Read the status line at the bottom of a workspace after each action. It reports success, and it explains errors.

## Screen readers

- Controls have accessible names, and the description in each tooltip is also offered as help text.
- Headings are marked, so you can move by heading through a workspace.
- Status lines are announced when they change, without moving the focus.
- In the guide, the topic list announces each topic's name and summary, and search results are announced as you type.

## High contrast

Briareus follows the Windows contrast setting. When you turn on a contrast theme in Windows, Briareus switches to the system colors without a restart.

> In a contrast theme, error and warning messages use the normal text color. Read the wording of the status line to tell an error from a success.

## Known limits

- Painting in Image Studio needs a mouse or another pointing device. Its other three workspaces work from the keyboard.
- The hue wheel in Color Studio works from the keyboard: press `H`, `S`, or `V`, then use the arrow keys. The sliders beside it do the same job.
