const repository = import.meta.env.GITHUB_REPOSITORY || "jiripolasek/SystemCenterExtension";
const storeId = "9NR7FDMS0CKF";

export const site = {
  name: "System Center for Command Palette",
  description: "Control Windows audio, displays, networks, and power from PowerToys Command Palette and its Dock.",
  repository: `https://github.com/${repository}`,
  powerToys: "https://apps.microsoft.com/detail/XP89DCGQ3K6VLD",
  storeId,
  systemCenterStore: `https://apps.microsoft.com/detail/${storeId}`,
  author: "https://jiripolasek.com",
  authorGitHub: "https://github.com/jiripolasek",
};

export function withBase(path = "") {
  return `${import.meta.env.BASE_URL.replace(/\/?$/, "/")}${path.replace(/^\/+/, "")}`;
}
