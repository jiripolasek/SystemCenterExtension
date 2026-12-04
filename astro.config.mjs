import { defineConfig } from "astro/config";

export default defineConfig({
  site: process.env.SITE_URL ?? "https://jiripolasek.github.io",
  base: process.env.BASE_PATH ?? "/SystemCenterExtension",
  output: "static",
  trailingSlash: "always",
  devToolbar: { enabled: false },
});
