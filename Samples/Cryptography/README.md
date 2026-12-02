# Hashing and Encryption samples

## Hash and verify text

1. Open **Hashing & Encryption**, select **Hash and verify**, and choose **Text**.
2. Type exactly `abc` and keep **UTF-8**, **SHA-256**, and **Hex (lowercase)** selected.
3. Select **Compute hashes**. Paste the digest below into **Expected digest**, then choose **Compare**.

```text
ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad
```

Select **Files** to hash [sample-note.txt](sample-note.txt). Select several algorithms together to calculate them from the same file pass. To use the plain checksum export with an external verifier, select one algorithm and lowercase hex. JSON and CSV reports include the algorithm and source metadata for each result.

## Encrypt text and decrypt it again

1. Select **Encrypt and decrypt**, **Encrypt**, and **Text**.
2. Choose **AES-256-GCM**, **Passphrase · Argon2id**, and **Base64**. Enter a passphrase and type the sample text.
3. Select **Encrypt**, then **Copy result**. Switch to **Decrypt** and paste the result into the input.
4. Enter the same passphrase and select **Decrypt**. The original sample text should reappear. Use a deliberately wrong passphrase to check the authentication error.

Use **File** mode to save an encrypted or decrypted file at a chosen destination. A fresh salt makes repeated encryptions produce different output. Keep the passphrase or raw key needed for decryption. **Copy new raw key** explicitly places that key on the Windows clipboard.

## Envelope and processing

The Briareus v1 binary envelope records a cipher, a key-derivation identifier, an iteration count, a fixed 1 MiB record size, the original byte length, and a random 32-byte salt. Argon2id uses 64 MiB, three passes, and one lane. PBKDF2-HMAC-SHA256 uses 600,000 iterations. A supplied symmetric key is diversified with HKDF-SHA256 before use. Each whole envelope has its own derived key. The record index determines a unique nonce within that envelope, and the authenticated data covers the header, record index, and record length. File decryption first verifies every record against the expected length and order. It then verifies the records again while writing staged output beside the destination, and renames the completed result. Files up to 64 GiB are accepted. [NIST GCM recommendation](https://csrc.nist.gov/pubs/sp/800/38/d/final) · [Microsoft cryptography guidance](https://learn.microsoft.com/en-us/dotnet/standard/security/cross-platform-cryptography) · [Bouncy Castle 2.7.0](https://www.bouncycastle.org/resources/new-release-bouncy-castle-c-2-7-0/)
