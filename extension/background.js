// Adds "Remind me" to the right-click menu and hands the choice to the Daikon app on this PC.
// Nothing leaves the computer, and the extension can only see a page after the user picks the menu entry.

const HOST = "com.daikon.reminders";
const MAX_SIDE = 2000;
const MAX_TEXT = 20000;

chrome.runtime.onInstalled.addListener(() => {
  chrome.contextMenus.removeAll(() => {
    chrome.contextMenus.create({
      id: "remind",
      title: "Remind me",
      contexts: ["selection", "image", "link", "page"],
    });
  });
});

chrome.contextMenus.onClicked.addListener((info, tab) => run(info, tab));
chrome.action.onClicked.addListener((tab) => run({ pageUrl: tab.url }, tab));

async function run(info, tab) {
  const request = await describe(info, tab);
  try {
    const reply = await chrome.runtime.sendNativeMessage(HOST, request);
    if (!reply?.ok) {
      throw new Error(reply?.error ?? "No answer");
    }
    chrome.action.setBadgeText({ text: "" });
    chrome.action.setTitle({ title: "Remind me about this page" });
  } catch (error) {
    console.error("Daikon:", error);
    chrome.action.setBadgeBackgroundColor({ color: "#c42b1c" });
    chrome.action.setBadgeText({ text: "!" });
    chrome.action.setTitle({ title: "Could not reach Daikon. Start the Daikon app once, then try again." });
  }
}

async function describe(info, tab) {
  const pageUrl = webUrl(info.pageUrl) ?? webUrl(tab?.url);
  const base = { sourceUrl: pageUrl, sourceApp: siteName(pageUrl) };

  if (info.mediaType === "image" && info.srcUrl) {
    const image = await getImage(info, tab);
    if (image) {
      return { ...base, kind: "image", image };
    }
  }

  if (info.selectionText) {
    return { ...base, kind: "text", text: (await getSelection(info, tab)).slice(0, MAX_TEXT) };
  }

  if (info.linkUrl) {
    return { ...base, kind: "text", text: info.linkUrl, sourceUrl: webUrl(info.linkUrl) ?? pageUrl };
  }

  return { ...base, kind: "text", text: tab?.title || pageUrl || "Web page" };
}

function webUrl(url) {
  return /^https?:/i.test(url ?? "") ? url : undefined;
}

function siteName(url) {
  return url ? new URL(url).hostname.replace(/^www\./, "") : undefined;
}

// info.selectionText has no line breaks, so prefer the page's own version.
async function getSelection(info, tab) {
  const text = await inPage(info, tab, () => getSelection().toString());
  return text?.trim() ? text : info.selectionText;
}

// Returns base64, or undefined. Tries the original first, and settles for what is visible on screen.
async function getImage(info, tab) {
  try {
    const response = await fetch(info.srcUrl);
    if (response.ok) {
      return await encode(await response.blob());
    }
  } catch {
    // The picture's server does not allow this; go on.
  }

  const area = await inPage(info, tab, findImage, [info.srcUrl]);
  if (!area) {
    return undefined;
  }

  if (area.data) {
    return area.data;
  }

  try {
    const shot = await chrome.tabs.captureVisibleTab(tab.windowId, { format: "png" });
    const scale = area.scale;
    return await encode(await (await fetch(shot)).blob(), {
      x: area.x * scale,
      y: area.y * scale,
      width: area.width * scale,
      height: area.height * scale,
    });
  } catch (error) {
    console.warn("Daikon: could not copy the picture.", error);
    return undefined;
  }
}

async function inPage(info, tab, func, args = []) {
  try {
    const [result] = await chrome.scripting.executeScript({
      target: { tabId: tab.id, frameIds: [info.frameId ?? 0] },
      func,
      args,
    });
    return result?.result;
  } catch {
    return undefined; // Browser pages and frames from other sites do not allow scripts.
  }
}

// Runs in the page.
async function findImage(url) {
  const image = [...document.images].find((i) => i.currentSrc === url || i.src === url);
  if (!image) {
    return undefined;
  }

  try {
    const canvas = document.createElement("canvas");
    const shrink = Math.min(1, 2000 / Math.max(image.naturalWidth, image.naturalHeight));
    canvas.width = Math.max(1, Math.round(image.naturalWidth * shrink));
    canvas.height = Math.max(1, Math.round(image.naturalHeight * shrink));
    canvas.getContext("2d").drawImage(image, 0, 0, canvas.width, canvas.height);
    return { data: canvas.toDataURL("image/png").split(",")[1] };
  } catch {
    // The canvas is off limits for pictures from another site; report the position for a screenshot.
  }

  // Positions inside a frame say nothing about the position in the tab.
  if (window !== window.top) {
    return undefined;
  }

  const r = image.getBoundingClientRect();
  const x = Math.max(0, r.left);
  const y = Math.max(0, r.top);
  const width = Math.min(innerWidth, r.right) - x;
  const height = Math.min(innerHeight, r.bottom) - y;
  return width > 0 && height > 0 ? { x, y, width, height, scale: devicePixelRatio } : undefined;
}

async function encode(blob, area) {
  const bitmap = area
    ? await createImageBitmap(blob, area.x, area.y, Math.max(1, area.width), Math.max(1, area.height))
    : await createImageBitmap(blob);
  const shrink = Math.min(1, MAX_SIDE / Math.max(bitmap.width, bitmap.height));
  const canvas = new OffscreenCanvas(
    Math.max(1, Math.round(bitmap.width * shrink)),
    Math.max(1, Math.round(bitmap.height * shrink)),
  );
  canvas.getContext("2d").drawImage(bitmap, 0, 0, canvas.width, canvas.height);
  const bytes = new Uint8Array(await (await canvas.convertToBlob({ type: "image/png" })).arrayBuffer());
  let binary = "";
  for (let i = 0; i < bytes.length; i += 0x8000) {
    binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  }
  return btoa(binary);
}
