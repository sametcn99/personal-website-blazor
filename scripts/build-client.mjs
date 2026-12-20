import { build } from "esbuild"
import { cp, readdir, rm } from "node:fs/promises"
import { createRequire } from "node:module"

const require = createRequire(import.meta.url)
const shared = {
  bundle: true,
  minify: true,
  format: "esm",
  outdir: "wwwroot/dist/js",
  entryNames: "[name].min",
  loader: { ".ttf": "dataurl" },
  // Monaco vendors its own DOMPurify. Use the audited dependency for both paths.
  plugins: [{
    name: "audited-dompurify",
    setup(builder) {
      builder.onResolve({ filter: /dompurify\/dompurify\.js$/ }, () => ({ path: require.resolve("dompurify") }))
    },
  }],
}

const entries = (await readdir("wwwroot/js")).filter(f => f.endsWith(".js")).map(f => "wwwroot/js/" + f)
await build({ ...shared, entryPoints: entries })
await build({ ...shared, entryPoints: {
  editor: "scripts/editor.mjs",
  worker: "./node_modules/monaco-editor/esm/vs/editor/editor.worker.js",
  highlight: "highlight.js/lib/common",
  syntax: "highlight.js/styles/atom-one-dark.css",
}})

// Mermaid resolves diagram loaders relative to import.meta.url at runtime.
// Keep the original module graph intact so all loaders share one registry.
const dist = "node_modules/mermaid/dist"
await cp(dist + "/mermaid.esm.min.mjs", "wwwroot/dist/js/diagram.min.js")
const loaders = "wwwroot/dist/js/chunks"
await rm(loaders, { recursive: true, force: true })
await cp(dist + "/chunks", loaders, {
  recursive: true,
  filter: source => !source.endsWith("/esm"), // unminified development graph
})
