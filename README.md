# System Center website

This branch contains the product site and privacy policy for System Center for Command Palette.

## Local development

Use Node.js 24 and run these commands from the website checkout.

```sh
npm ci
npm run dev
```

The development server serves the site at `http://127.0.0.1:4321/SystemCenterExtension/`. Open `privacy/` under the same base path for the policy. Run `npm run check` and `npm run build` for the production checks and static output.

## GitHub Pages

In the repository's **Settings > Pages**, choose **GitHub Actions** as the build source. A push to `pages` runs the Astro checks, builds the site, and deploys it to the `github-pages` environment.

The workflow reads the host and base path from GitHub Pages. Configure a custom domain in those settings to serve both pages from the domain root. To preview that layout locally, set `SITE_URL` to the origin and `BASE_PATH` to `/` before building. GitHub Actions also supplies `GITHUB_REPOSITORY` for links to the extension source.
