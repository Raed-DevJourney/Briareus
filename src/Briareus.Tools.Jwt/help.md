# JWT Viewer

The JWT Viewer decodes a JSON Web Token so you can read its header and claims. It works entirely on your computer and does not check the token's signature.

## When to use it

- See which claims a token carries, such as its subject, audience, and expiry.
- Check which algorithm a token says it uses.
- Find out whether a token is signed, unsigned, or encrypted.

## Quick start

1. Paste the token into **Encoded token**. A value that starts with `Bearer` is accepted as well.
2. Read **Protected header** and **Claims**.
3. Select **Clear** when you have finished.

## Read the result

| Area | What it shows |
| --- | --- |
| **Protected header** | The token's header as formatted JSON, including the algorithm |
| **Claims** | The token's payload as formatted JSON |
| The status line | Whether the token is signed, unsigned, or encrypted, or why it could not be read |

You can select and copy text from both areas.

### The three kinds of token

| Status | Meaning |
| --- | --- |
| Signature unverified | A signed token. The claims are readable, and Briareus has not checked that they are genuine |
| Unsigned token | The token declares no signature. Anyone could have written it |
| Claims are encrypted | An encrypted token. Only the header can be read without the key |

> Decoding is not verifying. Never trust the claims of a token because they decoded. Only the service that holds the key can confirm that a token is genuine and has not expired.

## Reading times in claims

Claims such as `exp`, `iat`, and `nbf` are times, written as the number of seconds since the start of 1970 in UTC. The viewer shows them as numbers and does not judge whether the token has expired.

## Limits

| Item | Limit |
| --- | --- |
| Token length | 131,072 characters |
| Nesting inside the header or claims | 64 levels |

## Privacy and safety

- The token is decoded in memory and is never sent or saved.
- **Clear** removes the token and the decoded text. Switching to another tool clears them too.
- Invisible and text-direction characters inside a claim are shown as `\u` codes, so a crafted token cannot hide or reorder what you read.

> A token is a credential. Do not paste a production token into any tool you do not trust, and clear it when you have finished.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| "Paste one complete compact JWT" | The value does not have three or five parts separated by periods. Copy the whole token, with no line breaks |
| A part "must use unpadded base64url encoding" | The token was altered in transit or copied incompletely. Remove any quotes and spaces around it |
| The claims are empty for an encrypted token | That is expected. The claims of an encrypted token cannot be read without its key |
| A name shows `\u` codes | The claim contains characters that are invisible or that change text direction. They are shown as codes on purpose |
