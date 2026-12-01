import { build } from "esbuild";
import { copyFile, lstat, mkdir, readFile, readdir, realpath, rm, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

const clientDirectory = await realpath(path.dirname(fileURLToPath(import.meta.url)));
const outputDirectory = path.join(clientDirectory, "dist");
await cleanOutput();

await build({
    absWorkingDir: clientDirectory,
    entryPoints: { editor: "src/app.js" },
    outdir: outputDirectory,
    chunkNames: "assets/[name]-[hash]",
    bundle: true,
    splitting: true,
    minify: true,
    format: "esm",
    platform: "browser",
    target: "edge120",
    legalComments: "eof",
    charset: "utf8"
});

await copyFile(path.join(clientDirectory, "index.html"), path.join(outputDirectory, "index.html"));
await writeFile(path.join(outputDirectory, "third-party-notices.txt"), await createNotices());

/** Clears only the generated sibling dist directory before writing the bundle. */
async function cleanOutput() {
    try {
        const entry = await lstat(outputDirectory);
        if (!entry.isDirectory() || entry.isSymbolicLink() || await realpath(outputDirectory) !== outputDirectory) {
            throw new Error("The Markdown build output must be a regular dist directory in WebClient.");
        }
        await rm(outputDirectory, { recursive: true });
    } catch (error) {
        if (error.code !== "ENOENT") throw error;
    }
    await mkdir(outputDirectory);
}

/** Collects the bundled runtime packages' license notices from the locked npm installation. */
async function createNotices() {
    const lock = JSON.parse(await readFile(path.join(clientDirectory, "package-lock.json"), "utf8"));
    const notices = ["Briareus Markdown Editor uses these open-source runtime packages."];
    for (const [location, metadata] of Object.entries(lock.packages)) {
        if (!location || metadata.dev) continue;
        const directory = path.join(clientDirectory, location);
        const packageInfo = JSON.parse(await readFile(path.join(directory, "package.json"), "utf8"));
        const licenseFiles = (await readdir(directory)).filter(name => /^(?:licen[cs]e|copying|notice)(?:\.[^/]+)?$/iu.test(name));
        const contents = await Promise.all(licenseFiles.sort().map(name => readFile(path.join(directory, name), "utf8")));
        notices.push(`${packageInfo.name} ${metadata.version}\nLicense: ${packageInfo.license ?? "See distributed notice"}\n${contents.join("\n\n").trim()}`);
    }
    return `${notices.join("\n\n--------------------\n\n")}\n`;
}
