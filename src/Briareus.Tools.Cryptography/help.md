# Hashing & Encryption

Hashing & Encryption has two workspaces. **Hash and verify** computes digests of text or files and compares them with a value you expect. **Encrypt and decrypt** protects text or a file with a passphrase or a key. All processing happens on your computer.

## When to use it

- Confirm that a downloaded file matches the checksum its publisher lists.
- Produce a checksum list for files you are about to send.
- Compute an HMAC for a message and a shared key.
- Protect a note or a file so that only someone with the passphrase can read it.

## Quick start: verify a download

1. Open **Hash and verify** and choose **Files**.
2. Select **Choose files** and pick the download.
3. Tick the algorithm the publisher used, usually **SHA-256**.
4. Select **Compute hashes**.
5. Paste the publisher's value into **Expected digest** and select **Compare**. The status line says whether they match.

## Hash and verify

### Choose the source

- **Text** hashes what you type or paste. Choose how the text becomes bytes, and whether line endings are normalized first. These two choices change the digest, so match the system you are comparing with.
- **Files** hashes one or more files you select.

### Choose algorithms

| Algorithm | Use |
| --- | --- |
| SHA-256, SHA-384, SHA-512 | General integrity checks |
| SHA3-256, SHA3-512 | Where SHA-3 is required |
| HMAC-SHA256, HMAC-SHA512 | Message authentication with a shared key. Enter the key in **HMAC key** and choose its representation |
| MD5 (legacy), SHA-1 (legacy) | Only to match an old checksum. Neither is safe against deliberate tampering |

You can tick several. They are all computed in one pass over the data.

### Read and export the results

- Choose the digest representation: lowercase hex, uppercase hex, or Base64.
- Select a result in **Digests** to inspect, compare, or copy it.
- **Copy digest** copies the selected value.
- **Save results** writes all results as a checksum manifest (`.txt`), a JSON report, or a CSV report.

## Encrypt and decrypt

### Encrypt

1. Open **Encrypt and decrypt** and choose **Encrypt**.
2. Choose **Text** or **File**.
3. Choose a **Cipher**: AES-256-GCM or ChaCha20-Poly1305. Both detect tampering.
4. Choose a **Key mode** and enter the passphrase or key.
5. For text, type it into the input. For a file, select **Choose file**.
6. Select **Encrypt**. For a file, you are asked where to save the result.

### Decrypt

1. Choose **Decrypt** and the same kind of source, **Text** or **File**.
2. Enter the same passphrase or key.
3. For text, paste the encoded result and choose the same text representation that was used to encrypt.
4. Select **Decrypt**.

You do not choose the cipher when decrypting. The encrypted result, called an envelope, records the cipher and the key settings.

### Passphrase or raw key

| Key mode | What you enter |
| --- | --- |
| A passphrase | Words you choose. Briareus strengthens them into a key, using Argon2id or PBKDF2 |
| A raw key | A key in hex or Base64. **Copy new raw key** generates a random key and puts it on the clipboard |

> Keep the passphrase or raw key somewhere safe. Briareus does not store it, and an envelope cannot be opened without it.

### Results

- **Copy result** copies the output. **Save result** writes it to a file.
- **Cancel** stops a long operation. The progress bar shows how far it has reached.
- When a file is decrypted, every part is verified before the output file appears, so a damaged or altered file never produces a partial result.

## Limits

| Item | Limit |
| --- | --- |
| Text to encrypt | About 1.9 MB |
| File to encrypt | 64 GiB |

## Privacy and safety

- Files, text, and keys stay on your computer.
- The key field is cleared after each operation.
- **Copy new raw key** places the key on the Windows clipboard. Paste it into a password manager, then copy something else to replace it.
- The envelope format belongs to Briareus. Use Briareus to decrypt what it encrypted.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| The digest does not match the publisher's | Check that you chose the same algorithm and representation. If they match and the digests differ, download the file again and do not open it |
| A text digest differs from another tool's | The text encoding or line-ending setting differs. Try the other choices |
| Decryption fails | The passphrase or key is wrong, the envelope was changed, or the text representation differs from the one used to encrypt |
| "Invalid or unsupported Briareus encryption envelope" | The input was not produced by this tool, or it is incomplete. Paste or select the whole result |
