import { copyFile, mkdir } from "node:fs/promises";

if (process.platform !== "win32" || !["x64", "arm64", "ia32"].includes(process.arch)) {
  throw new Error("Build the Briareus Windows compiler on a supported Windows architecture.");
}

const binary = new URL(`node_modules/@esbuild/win32-${process.arch}/esbuild.exe`, import.meta.url);
const output = new URL("dist/", import.meta.url);
await mkdir(output, { recursive: true });
await copyFile(binary, new URL("esbuild.exe", output));
await copyFile(new URL("node_modules/esbuild/LICENSE.md", import.meta.url), new URL("ESBUILD-LICENSE.md", output));
