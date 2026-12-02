# Assessment of the round-2 review

Written on 2026-12-02 in response to `briareus-review-round-2.md`. This is my check of that review against the code, not a second review of the project.

## 1. Verdict

The round-2 review is accurate where I checked it, and it is right about the things that matter most to me: six of its seven "new regression" items contain at least one fault in changes I made, and two of those are High.

I checked 25 of its claims. 19 hold, 2 are overstated, 2 are wrong, and 2 I could not reproduce. The review makes well over a hundred claims, so the rest are **not verified**. Section 5 says which.

Two things in it are out of date. The eight tools and my fixes are no longer uncommitted: they are in commits `b93c796` and `09faf7e`. And its test counts predate the help work, which is not committed yet.

## 2. How to read the labels

| Label | Meaning |
| --- | --- |
| **Measured** | I ran the code and observed the result |
| **Read** | I read the cited lines and the claim follows from them. I did not run it |
| **Overstated** | The fact is right and the stated consequence is not |
| **Wrong** | The claim does not hold |

## 3. The seven new items

These are about my own changes, so I checked every part of each.

| Item | Claim | My finding | Label |
| --- | --- | --- | --- |
| NEW-01 | Answering Yes to Image Studio's close prompt, then cancelling the close in another tool, disarms the prompt for good | Correct. The flag is set at `ImageStudioView.xaml.cs:92` and never cleared. XML Schema, which I copied the pattern from, clears its flag on every edit; I left that part out | Read |
| NEW-01 | The window handlers leak because they are not removed on `Unloaded` | The handlers are removed on `Closed`. A view lives as long as the application, so nothing leaks in practice | Overstated |
| NEW-02 | Icon Studio now freezes the window for seconds on a large master | Correct. Seven sizes from a 4,096 × 4,096 master take 2.5 s in a Release build and 3.6 s in Debug, on the UI thread. A 2,048 master takes 0.4 s. Before my change this path sampled four pixels per output pixel and was fast | Measured |
| NEW-03 | A `style` attribute over 4,096 characters is dropped, and the "not drawn" report does not mention it | Correct. The length gate predates me (`StudioSvg.cs:739`), but my report reads the names anyway and so hides the loss | Read |
| NEW-03 | Attributes are checked without regard to the element, so `rx` on a circle is not reported | Correct. I chose one global list to keep the check simple. The cost is the blind spot described | Read |
| NEW-03 | PNG export clamps to 4,096 pixels without saying so | Half right. The status line states the size actually written. It does not say that this is smaller than the size asked for | Overstated |
| NEW-03 | `512PX`, and units or `%` in stroke lengths, are rejected; a radial gradient's `%` radius uses the width, not the diagonal | Correct. The rejections produce an error message, not a silent wrong picture. The radius rule is a real deviation from SVG | Read |
| NEW-04 | An invalid JPEG quality blocks a PNG export | Correct. I validate the field before the file name, and so before the format, is known | Read |
| NEW-04 | Opening an SVG that the preview rejects leaves the previous picture on screen | Correct. The order of the two steps predates me, and I did not fix it | Read |
| NEW-05 | `EscapeFormatCharacters` exists three times | Correct, and deliberate. A shared library was outside the scope you chose, and I recorded the duplication as a trade-off. It should move when a shared library exists | Read |
| NEW-05 | Escaping is skipped for unformatted, large, XML, and Traffic text | Correct. I applied it to formatted JSON only, and said so for the Traffic list. The other paths I did not call out | Read |
| NEW-05 | Unicode tag characters (U+E0001 to U+E007F) pass through unescaped | **Wrong.** The JSON encoder escapes every character outside the Basic Multilingual Plane before my step runs. A claim containing U+E0041 and U+E007F is displayed as `\uDB40\uDC41\uDB40\uDC7F` in the JWT Viewer, the API Client, and the MCP Inspector | Measured |
| NEW-06 | Image Studio's files grew, and the new labels are not linked to their fields and inherit the tab color | Correct on all three | Read |
| NEW-07 | The busy-lock UI test depends on timing | Plausible. It has passed every time here, on a Debug build. On a faster build the filter could finish between two polls | Read; not reproduced |
| NEW-07 | The preview test leaks its browser and profile folder if it times out | Correct, on the timeout path only | Read |
| NEW-07 | `WebView2FactAttribute` handles only one kind of failure | Correct | Read |
| NEW-07 | `ChooseFile` proves nothing for an Open dialog, because the file already exists | Correct. The check predates me; I moved the helper without improving it | Read |

## 4. A sample of the other findings

I chose these because each could be checked quickly. They are a sample, not a ranking.

| Item | Claim | My finding | Label |
| --- | --- | --- | --- |
| SEC-01 | Agent Diagnostics ships a file that contains this computer's paths, and no `wwwroot` | Correct in the Debug output: `Briareus.DevUi.Host.staticwebassets.runtime.json` is in the plug-in folder and contains the user profile path, and there is no `wwwroot`. I did not inspect a published build | Measured |
| SEC-04 | The HTML parser sets no maximum depth | Correct (`HtmlMarkupDiagnostics.cs:22`). I did not run a deeply nested document to see the crash | Read |
| SEC-25 | A token with `"alg":"None"` and a signature is classed as signed | Correct (`JwtDecoder.cs:82` compares exactly). The viewer still labels it "Signature unverified", so the practical effect is small | Read |
| BUG-01 | Network Monitor does not take part in shutdown | Correct: nothing in the tool implements `IWorkspaceShutdown`. I did not check the five handle leaks | Read |
| BUG-04 | The MCP preview leaks a browser when cancelled | **Wrong, as I read it.** The preview is stored in its field before the cancellation check, so it stays hosted and is reused by the next request, and it is disposed when the resource or connection changes | Read |
| BUG-11 | The GraphQL variables box starts empty, not as `{}` | Correct. In XAML, `Text="{}"` is an escape sequence for an empty string (`ApiClientView.xaml:280`) | Read |
| Theme | `PasswordBox` has no themed style, so its caret is not set | Correct. The theme sets a caret brush for `TextBox` only, and five password boxes exist | Read |
| Tests | `ToolCatalogTests` fails | Not here: it passes on this computer. The review says it fails in a read-only sandbox, which I cannot reproduce | Measured, different environment |

## 5. What I did not verify

- **SEC-02, SEC-03, SEC-05 to SEC-20,** except the items in section 4. Several describe attacks that need a crafted input to confirm. They are specific and cite lines, which is a good sign, and it is not proof.
- **BUG-02, BUG-03, BUG-05 to BUG-16,** except BUG-11.
- **The counts** in the scorecard (118 `async void`, 13 file writers, 76 jammed lines, and the rest). The first matches my own count from the first review.
- **The feature roadmap** in section 8, which is opinion, not a claim to check.

Given that 2 of the 25 claims I checked were wrong, some of the unverified ones probably are too. Confirm an item before spending time on its fix.

## 6. What I recommend

1. **Fix the faults I introduced, now.** NEW-01, NEW-02, both parts of NEW-04, and the three test weaknesses in NEW-07. NEW-01 can lose work silently and NEW-02 freezes the window.
2. **Fix SEC-01 before anything is published.** It is confirmed, and it is the only finding that leaks information about the build computer.
3. **Take the review's Phase 1 and Phase 2 in its order,** confirming each security item with a failing test first. Its ordering matches the order I proposed in `briareus-review.md` section 12, with security added in front.
4. **Do the shared library next (its Phase 3).** It is what removes NEW-05's duplication, the thirteen file writers, and the per-tool close handling that produced NEW-01. I agree with the review that a shell-owned close contract is the real fix for NEW-01; resetting the flag is the short-term one.

## 7. Where the review and I differ

- **On severity.** It calls the overall state "release-blocking". For a tool you run yourself, I would call SEC-01, NEW-01, and NEW-02 urgent and most of the rest important. For a tool you distribute to others, I agree with it.
- **On my Image Studio changes.** It counts the growth of two files against them. That is fair as a measurement. The growth came from adding the SVG features and prompts you asked for to a design that has no view models; the remedy is the restructuring both reviews recommend, not removing the features.

## 8. What was done afterwards

Applied on 2026-12-02. NEW-01, NEW-02, NEW-03, NEW-04, NEW-06 and NEW-07 are fixed; the details and the evidence are in `image-studio-review.md` section 10.2. Two points differ from the plan above:

- **NEW-01** is fixed by not remembering the answer at all, which is simpler than resetting it. A shell-owned close contract is still the better long-term design.
- **NEW-07:** the busy-lock UI test is still timing-dependent. It passed in every run here, in Debug.

NEW-05 and SEC-01 were outside the chosen scope and are unchanged. SEC-01 should still be fixed before anything is published.
