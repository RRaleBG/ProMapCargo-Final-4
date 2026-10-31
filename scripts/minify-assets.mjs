// Writes a minified copy (x.min.js / x.min.css) next to every script and stylesheet of the
// web app (wwwroot/js, wwwroot/css; not wwwroot/lib). Outside Development the API serves the
// copy instead of the original (Infrastructure/MinifiedAssetsMiddleware.cs), as long as it is
// not older than the original. The Docker build runs this itself.
//
//   npm run assets:min
import { transform } from "esbuild";
import { readdir, readFile, writeFile } from "node:fs/promises";
import { join, extname } from "node:path";

const roots = ["wwwroot/js", "wwwroot/css"];
let before = 0;
let after = 0;

async function* files(dir) {
    for (const entry of await readdir(dir, { withFileTypes: true })) {
        const path = join(dir, entry.name);
        if (entry.isDirectory()) yield* files(path);
        else if (/\.(js|css)$/.test(entry.name) && !/\.min\.(js|css)$/.test(entry.name)) yield path;
    }
}

for (const root of roots) {
    for await (const path of files(root)) {
        const source = await readFile(path, "utf8");
        const ext = extname(path);
        // Scripts are classic <script> files sharing window globals: minify whitespace and
        // syntax, keep top-level names (no bundling, no renaming across files).
        const result = await transform(source, {
            loader: ext.slice(1),
            minify: true,
            target: ext === ".js" ? "es2020" : undefined,
            legalComments: "none",
        });
        await writeFile(path.replace(/\.(js|css)$/, ".min.$1"), result.code);
        before += Buffer.byteLength(source);
        after += Buffer.byteLength(result.code);
    }
}

console.log(`minified: ${(before / 1024).toFixed(0)} KB -> ${(after / 1024).toFixed(0)} KB`);
