using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Briareus.Contracts;
using Microsoft.Win32;

namespace Briareus.Tools.Cryptography;

/// <summary>Coordinates local hash verification and authenticated text and file operations.</summary>
public partial class CryptographyView : UserControl, IWorkspaceShutdown
{
    private const int MaximumTextPlaintextBytes = 1_900_000;
    private readonly HashChoice[] choices = CryptographyHashes.Algorithms
        .Select(item => new HashChoice(item) { IsSelected = item.Name == "SHA-256" }).ToArray();
    private IReadOnlyList<CryptoHashResult> hashResults = [];
    private string[] hashFiles = [];
    private string? cryptoFile;
    private CipherResult? cipherResult;
    private CancellationTokenSource? running;
    private TaskCompletionSource? completion;
    private bool initialized;

    /// <summary>Builds the initial text hashing workspace and fills supported options.</summary>
    public CryptographyView()
    {
        InitializeComponent();
        FillChoices();
        HashAlgorithms.ItemsSource = choices;
        initialized = true;
        UpdateCryptoOptions();
    }

    /// <inheritdoc />
    public bool RequiresShutdown => completion is not null;

    /// <inheritdoc />
    public async Task ShutdownAsync()
    {
        if (running is { } active && completion is { } pending)
        {
            await active.CancelAsync();
            await pending.Task;
        }
    }

    /// <summary>Configures the option labels and their underlying typed values.</summary>
    private void FillChoices()
    {
        SetOptions(HashInputEncoding, new Choice<CryptoInputEncoding>(CryptoInputEncoding.Utf8, "UTF-8"),
            new(CryptoInputEncoding.Utf16LittleEndian, "UTF-16 LE"), new(CryptoInputEncoding.Utf16BigEndian, "UTF-16 BE"),
            new(CryptoInputEncoding.Ascii, "ASCII"), new(CryptoInputEncoding.Hex, "Hex"), new(CryptoInputEncoding.Base64, "Base64"));
        SetOptions(HashLineEndings, new Choice<CryptoLineEndings>(CryptoLineEndings.Preserve, "Keep line endings"),
            new(CryptoLineEndings.Lf, "Normalize to LF"), new(CryptoLineEndings.Crlf, "Normalize to CRLF"));
        SetOptions(HashKeyEncoding, new Choice<CryptoInputEncoding>(CryptoInputEncoding.Utf8, "UTF-8"),
            new(CryptoInputEncoding.Hex, "Hex"), new(CryptoInputEncoding.Base64, "Base64"));
        SetOptions(DigestEncoding, new Choice<CryptoOutputEncoding>(CryptoOutputEncoding.HexLower, "Hex (lowercase)"),
            new(CryptoOutputEncoding.HexUpper, "Hex (uppercase)"), new(CryptoOutputEncoding.Base64, "Base64"));
        SetOptions(CipherSelect, new Choice<EnvelopeCipher>(EnvelopeCipher.Aes256Gcm, "AES-256-GCM"),
            new(EnvelopeCipher.Aes128Gcm, "AES-128-GCM"), new(EnvelopeCipher.ChaCha20Poly1305, "ChaCha20-Poly1305"));
        SetOptions(KeyMode, new Choice<EnvelopeKdf>(EnvelopeKdf.Argon2id, "Passphrase · Argon2id"),
            new(EnvelopeKdf.Pbkdf2Sha256, "Passphrase · PBKDF2-SHA256"), new(EnvelopeKdf.RawKey, "Raw symmetric key"));
        SetOptions(KeyEncoding, new Choice<CryptoInputEncoding>(CryptoInputEncoding.Hex, "Hex"), new(CryptoInputEncoding.Base64, "Base64"));
        SetOptions(CiphertextEncoding, new Choice<CryptoOutputEncoding>(CryptoOutputEncoding.Base64, "Base64"),
            new(CryptoOutputEncoding.Base64Url, "Base64URL"), new(CryptoOutputEncoding.HexLower, "Hexadecimal"));
    }

    /// <summary>Attaches readable choices to their WPF control.</summary>
    private static void SetOptions<T>(ComboBox box, params Choice<T>[] items)
    {
        box.ItemsSource = items;
        box.DisplayMemberPath = nameof(Choice<T>.Label);
        box.SelectedIndex = 0;
    }

    /// <summary>Reads the typed value behind a displayed option.</summary>
    private static T ReadOption<T>(ComboBox option) => ((Choice<T>)option.SelectedItem).Value;

    /// <summary>Shows the text or file source while preserving its draft.</summary>
    private void OnHashSourceChanged(object sender, SelectionChangedEventArgs args)
    {
        if (initialized)
        {
            HashTextPanel.Visibility = HashSource.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            HashFilePanel.Visibility = HashSource.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>Selects the files for the next one-pass digest report.</summary>
    private void OnPickHashFiles(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFileDialog { Title = "Choose files to hash", Filter = "All files|*.*", Multiselect = true };
        if (picker.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        hashFiles = picker.FileNames;
        var names = string.Join(", ", hashFiles.Take(5).Select(path => Path.GetFileName(path)));
        HashFilesLabel.Text = hashFiles.Length > 5 ? $"{hashFiles.Length} files · {names}, …" : names;
    }

    /// <summary>Starts a single pass over the requested text or files and displays a completed result set.</summary>
    private async void OnComputeHashes(object sender, RoutedEventArgs args)
    {
        var selected = choices.Where(choice => choice.IsSelected).ToArray();
        var algorithms = selected.Select(choice => choice.Algorithm.Name).ToArray();
        var files = HashSource.SelectedIndex == 1 ? hashFiles : null;
        var text = HashInput.Text;
        var encoding = ReadOption<CryptoInputEncoding>(HashInputEncoding);
        var lineEndings = ReadOption<CryptoLineEndings>(HashLineEndings);
        var keyEncoding = ReadOption<CryptoInputEncoding>(HashKeyEncoding);
        ClearHashResults();
        await RunAsync("Computing digests…", async (progress, token) =>
        {
            byte[] key = [];
            try
            {
                if (selected.Any(choice => choice.Algorithm.RequiresKey))
                {
                    key = ReadAndClearPassword(HashKey, keyEncoding);
                }

                hashResults = await Task.Run(
                    () => ComputeHashesAsync(files, text, encoding, lineEndings, algorithms, key, progress, token), token);
                HashResults.ItemsSource = hashResults.Select(result => new HashRow(result)).ToArray();
                HashResults.SelectedIndex = hashResults.Count == 0 ? -1 : 0;
                SaveHashesButton.IsEnabled = hashResults.Count != 0;
                SetStatus($"Computed {hashResults.Count:N0} digests.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        });
    }

    /// <summary>Computes text or per-file hashes without buffering entire files.</summary>
    private static async Task<IReadOnlyList<CryptoHashResult>> ComputeHashesAsync(string[]? files, string text,
        CryptoInputEncoding encoding, CryptoLineEndings lineEndings, string[] algorithms, byte[] key,
        IProgress<double> progress, CancellationToken token)
    {
        if (files is null)
        {
            var input = CryptographyText.ReadInput(text, encoding, lineEndings);
            try
            {
                using var source = new MemoryStream(input, writable: false);
                return await CryptographyHashes.HashAsync(source, "Typed text", source.Length, algorithms, key, null, token);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(input);
            }
        }

        if (files.Length == 0)
        {
            throw new InvalidOperationException("Select one or more files to hash.");
        }

        var total = Math.Max(1L, files.Sum(path => new FileInfo(path).Length));
        var results = new List<CryptoHashResult>();
        long completed = 0;
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var counter = new ByteProgress(completed, total, progress);
            results.AddRange(await CryptographyHashes.HashAsync(input, Path.GetFileName(file), input.Length, algorithms, key, counter, token));
            completed += input.Length;
        }

        return results;
    }

    /// <summary>Clears results when beginning another hash operation.</summary>
    private void ClearHashResults()
    {
        hashResults = [];
        HashResults.ItemsSource = null;
        SelectedDigest.Clear();
        VerifyStatus.Text = "";
        SaveHashesButton.IsEnabled = false;
    }

    /// <summary>Refreshes the digest when the representation changes.</summary>
    private void OnDigestEncodingChanged(object sender, SelectionChangedEventArgs args) => UpdateSelectedDigest();

    /// <summary>Refreshes the digest when the selected result changes.</summary>
    private void OnHashResultSelected(object sender, SelectionChangedEventArgs args) => UpdateSelectedDigest();

    /// <summary>Clears stale comparison information after the expected value changes.</summary>
    private void OnExpectedDigestChanged(object sender, TextChangedEventArgs args)
    {
        if (initialized)
        {
            UpdateVerifyAction();
        }
    }

    /// <summary>Resets comparison feedback and determines whether both digest values are available.</summary>
    private void UpdateVerifyAction()
    {
        VerifyStatus.Text = "";
        VerifyButton.IsEnabled = HashResults.SelectedItem is HashRow && ExpectedDigest.Text.Length != 0;
    }

    /// <summary>Updates action states and displays the selected digest.</summary>
    private void UpdateSelectedDigest()
    {
        if (!initialized)
        {
            return;
        }

        var selected = HashResults.SelectedItem as HashRow;
        SelectedDigest.Text = selected is null ? "" : CryptographyText.Format(selected.Result.Digest,
            ReadOption<CryptoOutputEncoding>(DigestEncoding));
        CopyDigestButton.IsEnabled = selected is not null;
        UpdateVerifyAction();
    }

    /// <summary>Compares the selected digest to the user's expected bytes.</summary>
    private void OnVerifyHash(object sender, RoutedEventArgs args)
    {
        if (HashResults.SelectedItem is not HashRow row)
        {
            return;
        }

        try
        {
            var match = CryptographyHashes.Matches(row.Result.Digest, ExpectedDigest.Text, ReadOption<CryptoOutputEncoding>(DigestEncoding));
            VerifyStatus.Text = match ? "Match" : "Mismatch";
            VerifyStatus.SetResourceReference(TextBlock.ForegroundProperty, match ? "AccentBrush" : "ErrorBrush");
        }
        catch (FormatException)
        {
            VerifyStatus.Text = "The expected digest does not match the selected representation.";
            VerifyStatus.SetResourceReference(TextBlock.ForegroundProperty, "ErrorBrush");
        }

        Announce(VerifyStatus);
    }

    /// <summary>Copies the selected displayed digest.</summary>
    private void OnCopyDigest(object sender, RoutedEventArgs args) => CopyText(SelectedDigest.Text, "Digest copied.");

    /// <summary>Exports completed hash results in the selected structured or plain-text format.</summary>
    private async void OnSaveHashes(object sender, RoutedEventArgs args)
    {
        var picker = new SaveFileDialog { Title = "Save hash results", FileName = "checksums", DefaultExt = ".txt",
            Filter = "Checksum manifest|*.txt|JSON report|*.json|CSV report|*.csv", OverwritePrompt = false };
        if (!ChooseDestination(picker, out var overwrite))
        {
            return;
        }

        var encoding = ReadOption<CryptoOutputEncoding>(DigestEncoding);
        var export = picker.FilterIndex switch
        {
            2 => CryptographyHashes.CreateJson(hashResults, encoding),
            3 => CryptographyHashes.CreateCsv(hashResults, encoding),
            _ => CryptographyHashes.CreateManifest(hashResults, encoding)
        };
        await SaveBytesAsync(picker.FileName, overwrite, CryptographyText.Utf8.GetBytes(export));
    }

    /// <summary>Switches encryption controls between text, file, encrypt, and decrypt workflows.</summary>
    private void OnCryptoOptionsChanged(object sender, SelectionChangedEventArgs args)
    {
        if (initialized)
        {
            UpdateCryptoOptions();
        }
    }

    /// <summary>Refreshes the controls that apply to the chosen encryption workflow.</summary>
    private void UpdateCryptoOptions()
    {
        var decrypt = CryptoOperation.SelectedIndex == 1;
        var file = CryptoSource.SelectedIndex == 1;
        var raw = ReadOption<EnvelopeKdf>(KeyMode) == EnvelopeKdf.RawKey;
        CryptoFilePanel.Visibility = file ? Visibility.Visible : Visibility.Collapsed;
        CryptoFileDescription.Visibility = file ? Visibility.Visible : Visibility.Collapsed;
        CryptoTextPanel.Visibility = file ? Visibility.Collapsed : Visibility.Visible;
        CipherSelect.IsEnabled = !decrypt;
        KeyEncoding.Visibility = raw ? Visibility.Visible : Visibility.Collapsed;
        GenerateKeyButton.Visibility = raw && !decrypt ? Visibility.Visible : Visibility.Collapsed;
        CryptoInputLabel.Text = decrypt ? "Encrypted input" : "Plaintext input";
        CryptoRunLabel.Text = decrypt ? "_Decrypt" : "_Encrypt";
        AutomationProperties.SetName(CryptoRun, decrypt ? "Decrypt" : "Encrypt");
        KeyHint.Text = decrypt
            ? "The encrypted data specifies its cipher and derivation settings."
            : raw ? $"Enter a {CryptographyEnvelope.KeySize(ReadOption<EnvelopeCipher>(CipherSelect))}-byte key."
            : "The passphrase is cleared when you run the operation.";
    }

    /// <summary>Generates a fresh raw key in the selected format and explicitly copies it.</summary>
    private void OnCopyNewKey(object sender, RoutedEventArgs args)
    {
        var key = RandomNumberGenerator.GetBytes(CryptographyEnvelope.KeySize(ReadOption<EnvelopeCipher>(CipherSelect)));
        try
        {
            var format = ReadOption<CryptoInputEncoding>(KeyEncoding) == CryptoInputEncoding.Hex
                ? CryptoOutputEncoding.HexLower : CryptoOutputEncoding.Base64;
            CopyText(CryptographyText.Format(key, format), "New key copied. Store it securely and paste it into the key field.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Selects a local source file for encryption or decryption.</summary>
    private void OnPickCryptoFile(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFileDialog { Title = "Choose the source file", Filter = "All files|*.*" };
        if (picker.ShowDialog(Window.GetWindow(this)) == true)
        {
            cryptoFile = picker.FileName;
            CryptoFileLabel.Text = Path.GetFileName(cryptoFile);
        }
    }

    /// <summary>Runs the selected authenticated encryption or decryption workflow.</summary>
    private async void OnTransform(object sender, RoutedEventArgs args)
    {
        var decrypt = CryptoOperation.SelectedIndex == 1;
        var cipher = ReadOption<EnvelopeCipher>(CipherSelect);
        var kdf = ReadOption<EnvelopeKdf>(KeyMode);
        var keyEncoding = kdf == EnvelopeKdf.RawKey ? ReadOption<CryptoInputEncoding>(KeyEncoding) : CryptoInputEncoding.Utf8;
        var encoding = ReadOption<CryptoOutputEncoding>(CiphertextEncoding);
        var input = CryptoInput.Text;
        var source = CryptoSource.SelectedIndex == 1 ? cryptoFile : null;
        if (CryptoSource.SelectedIndex == 1 && source is null)
        {
            SetStatus("Choose a source file first.", true);
            return;
        }

        string? destination = null;
        var overwrite = false;
        if (source is not null)
        {
            var picker = new SaveFileDialog
            {
                Title = decrypt ? "Save decrypted file" : "Save encrypted file",
                FileName = decrypt ? Path.GetFileNameWithoutExtension(source) + "-decrypted" : Path.GetFileName(source) + ".enc",
                Filter = "All files|*.*",
                OverwritePrompt = false
            };
            if (!ChooseDestination(picker, out overwrite))
            {
                return;
            }

            destination = picker.FileName;
        }

        ClearCipherOutput();
        await RunAsync(decrypt ? "Authenticating encrypted data…" : "Encrypting…", async (progress, token) =>
        {
            byte[] key = [];
            try
            {
                key = ReadAndClearPassword(EncryptionSecret, keyEncoding);
                if (source is not null && destination is not null)
                {
                    await Task.Run(() => CryptographyEnvelope.TransformFileAsync(source, destination, overwrite, decrypt,
                        cipher, kdf, key, progress, token), token);
                    SetStatus(decrypt ? "Authenticated and saved the decrypted file." : "Saved the encrypted file.");
                    return;
                }

                var result = await Task.Run(() => TransformTextAsync(input, cipher, kdf, key, decrypt, encoding, token), token);
                cipherResult = new(result, !decrypt, encoding);
                CryptoOutput.Text = result;
                CopyCryptoButton.IsEnabled = true;
                SaveCryptoButton.IsEnabled = true;
                SetStatus(decrypt ? "Authenticated and decrypted the text." : "Encrypted the text.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        });
    }

    /// <summary>Translates text to bytes, runs authenticated cryptography, and clears temporary plaintext buffers.</summary>
    private static async Task<string> TransformTextAsync(string input, EnvelopeCipher cipher, EnvelopeKdf kdf,
        byte[] key, bool decrypt, CryptoOutputEncoding encoding, CancellationToken token)
    {
        if (!decrypt && CryptographyText.Utf8.GetByteCount(input) > MaximumTextPlaintextBytes)
        {
            throw new ArgumentException("Use File mode for plaintext larger than 1.9 MB.");
        }

        var bytes = decrypt ? CryptographyText.Decode(input, encoding) : CryptographyText.Utf8.GetBytes(input);
        using var source = new MemoryStream(bytes, writable: false);
        using var result = new MemoryStream();
        try
        {
            if (decrypt)
            {
                await CryptographyEnvelope.DecryptAsync(source, result, key, kdf == EnvelopeKdf.RawKey, token);
            }
            else
            {
                await CryptographyEnvelope.EncryptAsync(source, result, source.Length, cipher, kdf, key, null, token);
            }

            return decrypt ? CryptographyText.Utf8.GetString(result.GetBuffer().AsSpan(0, (int)result.Length))
                : CryptographyText.Format(result.GetBuffer().AsSpan(0, (int)result.Length), encoding);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            CryptographicOperations.ZeroMemory(result.GetBuffer());
        }
    }

    /// <summary>Clears the previous encryption result and disables its actions.</summary>
    private void ClearCipherOutput()
    {
        cipherResult = null;
        CryptoOutput.Clear();
        CopyCryptoButton.IsEnabled = false;
        SaveCryptoButton.IsEnabled = false;
    }

    /// <summary>Copies the completed text when the user selects Copy result.</summary>
    private void OnCopyCipherOutput(object sender, RoutedEventArgs args)
    {
        if (cipherResult is { } result)
        {
            CopyText(result.Text, "Result copied.");
        }
    }

    /// <summary>Saves the completed text or the encrypted binary envelope.</summary>
    private async void OnSaveCipherOutput(object sender, RoutedEventArgs args)
    {
        if (cipherResult is not { } result)
        {
            return;
        }

        var picker = new SaveFileDialog { Title = "Save result", FileName = result.IsCiphertext ? "encrypted" : "decrypted",
            Filter = result.IsCiphertext ? "Encoded text|*.txt|Binary envelope|*.enc" : "Plain text|*.txt",
            DefaultExt = ".txt", OverwritePrompt = false };
        if (ChooseDestination(picker, out var overwrite))
        {
            var data = result.IsCiphertext && picker.FilterIndex == 2
                ? CryptographyText.Decode(result.Text, result.Encoding) : CryptographyText.Utf8.GetBytes(result.Text);
            await SaveBytesAsync(picker.FileName, overwrite, data);
        }
    }

    /// <summary>Writes selected data through the atomic output path and clears the caller's byte buffer.</summary>
    private async Task SaveBytesAsync(string path, bool overwrite, byte[] data)
    {
        try
        {
            await RunAsync("Saving…", async (_, token) =>
            {
                await CryptographyEnvelope.WriteAtomicallyAsync(path, overwrite,
                    output => output.WriteAsync(data, token).AsTask(), token);
                SetStatus("Saved the result.");
            });
        }
        finally
        {
            CryptographicOperations.ZeroMemory(data);
        }
    }

    /// <summary>Reads a Windows-selected destination and confirms replacing an existing file.</summary>
    private bool ChooseDestination(SaveFileDialog picker, out bool overwrite)
    {
        overwrite = false;
        var window = Window.GetWindow(this);
        if (picker.ShowDialog(window) != true)
        {
            return false;
        }

        overwrite = File.Exists(picker.FileName);
        return !overwrite || MessageBox.Show(window, "Replace the existing file with this result?",
            "Confirm replacement", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    /// <summary>Copies a secret into a clearable character buffer and decodes it to bytes.</summary>
    private static byte[] ReadAndClearPassword(PasswordBox box, CryptoInputEncoding encoding)
    {
        using var password = box.SecurePassword;
        box.Clear();
        var chars = new char[password.Length];
        var pointer = Marshal.SecureStringToGlobalAllocUnicode(password);
        try
        {
            Marshal.Copy(pointer, chars, 0, chars.Length);
            return CryptographyText.ReadSecret(chars, encoding);
        }
        finally
        {
            Array.Clear(chars);
            Marshal.ZeroFreeGlobalAllocUnicode(pointer);
        }
    }

    /// <summary>Runs one cancellable action and reports a completed outcome.</summary>
    private async Task RunAsync(string working, Func<IProgress<double>, CancellationToken, Task> action)
    {
        if (running is not null)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        running = cancellation;
        completion = pending;
        Workspaces.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;
        CancelButton.IsEnabled = true;
        WorkProgress.Visibility = Visibility.Visible;
        WorkProgress.Value = 0;
        SetStatus(working);
        var uiProgress = new Progress<int>(percent =>
        {
            if (running == cancellation)
            {
                WorkProgress.Value = percent / 100d;
            }
        });
        try
        {
            await action(new CoalescingProgress(uiProgress), cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            SetStatus("Cancelled.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException or
            CryptographicException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            SetStatus(ex.Message, true);
        }
        finally
        {
            running = null;
            completion = null;
            Workspaces.IsEnabled = true;
            CancelButton.Visibility = Visibility.Collapsed;
            WorkProgress.Visibility = Visibility.Collapsed;
            pending.TrySetResult();
        }
    }

    /// <summary>Requests cancellation at the next safe interruption point.</summary>
    private void OnCancel(object sender, RoutedEventArgs args)
    {
        running?.Cancel();
        CancelButton.IsEnabled = false;
        SetStatus("Cancelling…");
    }

    /// <summary>Regional tool navigation removes masked keys from the cached workspace.</summary>
    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        running?.Cancel();
        HashKey.Clear();
        EncryptionSecret.Clear();
    }

    /// <summary>Copies text intentionally and reports a busy clipboard.</summary>
    private void CopyText(string value, string feedback)
    {
        try
        {
            Clipboard.SetText(value);
            SetStatus(feedback);
        }
        catch (ExternalException)
        {
            SetStatus("The clipboard is busy. Please try again.", true);
        }
    }

    /// <summary>Sets the status message with a theme color and accessible announcement.</summary>
    private void SetStatus(string value, bool isError = false)
    {
        Status.Text = value;
        Status.SetResourceReference(TextBlock.ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        Announce(Status);
    }

    /// <summary>Notifies assistive technology of changed status text.</summary>
    private static void Announce(TextBlock block) =>
        UIElementAutomationPeer.CreatePeerForElement(block)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    /// <summary>Associates a user-facing label with a typed option.</summary>
    private sealed record Choice<T>(T Value, string Label);

    /// <summary>Tracks a hashing algorithm's selection state.</summary>
    private sealed class HashChoice(CryptoAlgorithm algorithm)
    {
        /// <summary>Gets the algorithm associated with this choice.</summary>
        public CryptoAlgorithm Algorithm { get; } = algorithm;
        /// <summary>Gets the label used in the workspace.</summary>
        public string Label => Algorithm.Label;
        /// <summary>Gets or sets whether this algorithm will be computed.</summary>
        public bool IsSelected { get; set; }
    }

    /// <summary>Displays the source name and algorithm for one computed digest.</summary>
    private sealed record HashRow(CryptoHashResult Result)
    {
        /// <summary>Gets the row text shown in the result list.</summary>
        public string Label => $"{Result.Algorithm} · {Result.Source}";
    }

    /// <summary>Stores the latest complete text output and its representation.</summary>
    private sealed record CipherResult(string Text, bool IsCiphertext, CryptoOutputEncoding Encoding);

    /// <summary>Translates bytes read from one input to aggregate batch progress.</summary>
    private sealed class ByteProgress(long completed, long total, IProgress<double> progress) : IProgress<long>
    {
        /// <inheritdoc />
        public void Report(long value) => progress.Report((completed + value) / (double)total);
    }

    /// <summary>Reports whole percentage changes to keep large operations from flooding the dispatcher.</summary>
    private sealed class CoalescingProgress(IProgress<int> progress) : IProgress<double>
    {
        private int last = -1;

        /// <inheritdoc />
        public void Report(double value)
        {
            var percentage = (int)(Math.Clamp(value, 0, 1) * 100);
            if (percentage != last)
            {
                last = percentage;
                progress.Report(percentage);
            }
        }
    }
}
