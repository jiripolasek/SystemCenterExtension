const repository = import.meta.env.GITHUB_REPOSITORY;

export const site = {
  description: "Control Windows audio, displays, networks, and power from PowerToys Command Palette and its Dock.",
  repository: repository ? `https://github.com/${repository}` : undefined,
  powerToys: "https://apps.microsoft.com/detail/XP89DCGQ3K6VLD",
  author: "https://jiripolasek.com",
  authorGitHub: "https://github.com/jiripolasek",
};

export function withBase(path = "") {
  return `${import.meta.env.BASE_URL.replace(/\/?$/, "/")}${path.replace(/^\/+/, "")}`;
}
