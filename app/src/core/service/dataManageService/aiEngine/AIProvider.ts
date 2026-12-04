import { Settings } from "@/core/service/Settings";
import { createOpenAI } from "@ai-sdk/openai";
import { createOpenAICompatible } from "@ai-sdk/openai-compatible";
import { fetch as tauriFetch } from "@tauri-apps/plugin-http";
import { defaultSettingsMiddleware, wrapLanguageModel } from "ai";
import { resolveHttpRequestBody } from "./AIHttpBody";
import { parseAIRequestHeaders } from "./AIRequestHeaders";

export type AIProvider = "compatible" | "openai";
export const astraModel = "gpt-6.2-astra";
export const openAIBaseURL = "https://api.openai.com/v1";

export function sessionScope(projectUri: string, provider: AIProvider) {
  // The compatible provider keeps the existing on-disk conversation keys.
  return provider === "openai" ? `openai-responses:${projectUri}` : projectUri;
}

export function compatibleLabel(url: string) {
  try {
    if (new URL(url).hostname.toLowerCase() === "api.deepseek.com") return "DeepSeek";
  } catch { /* An incomplete address can be edited in Settings. */ }
  return "OpenAI-compatible";
}

export async function fetchModelAPI(url: Parameters<typeof fetch>[0], init?: RequestInit) {
  return tauriFetch(url, {
    ...init,
    body: await resolveHttpRequestBody(init?.body),
    mode: "cors",
  });
}

export function createConfiguredModel(provider: AIProvider, fetchImpl: typeof fetch = fetchModelAPI) {
  if (provider === "openai") {
    const apiKey = Settings.openAIResponsesKey.trim();
    if (!apiKey) throw new Error("请先在「设置 → AI → API」填写 OpenAI API 密钥。");
    const openai = createOpenAI({ baseURL: openAIBaseURL, apiKey, fetch: fetchImpl });
    return wrapLanguageModel({
      model: openai.responses(astraModel),
      middleware: defaultSettingsMiddleware({
        settings: { providerOptions: { openai: {
          store: false, forceReasoning: true, reasoningEffort: "medium", parallelToolCalls: false,
        } } },
      }),
    });
  }
  const compatible = createOpenAICompatible({
    name: "project-graph",
    baseURL: Settings.aiApiBaseUrl,
    apiKey: Settings.aiApiKey || undefined,
    headers: parseAIRequestHeaders(Settings.aiCustomHeaders),
    includeUsage: true,
    fetch: fetchImpl,
  });
  return compatible.chatModel(Settings.aiModel);
}
