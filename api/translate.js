// api/translate.js
// Vercel serverless функция — превежда текстове през DeepL API.
// API ключът се пази само тук (environment variable), никога в клиентския код.
//
// НАСТРОЙКА (задължителна преди да проработи):
// 1. Регистрирай безплатен акаунт в https://www.deepl.com/pro-api
//    (Free tier: 500 000 знака/месец безплатно — напълно достатъчно за меню)
// 2. Копирай своя API ключ (завършва на ":fx" за free акаунт)
// 3. Vercel Dashboard → твоя проект → Settings → Environment Variables
//    → добави DEEPL_API_KEY = твоя ключ → Redeploy проекта
// 4. Supabase → SQL Editor → пусни supabase/migrations/003_is_admin.sql

// Публични данни, същите като в admin.js
const SUPABASE_URL = "https://rhqirgmxfaeqsihuvqym.supabase.co";
const SUPABASE_ANON_KEY = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6InJocWlyZ214ZmFlcXNpaHV2cXltIiwicm9sZSI6ImFub24iLCJpYXQiOjE3ODI5OTUwOTQsImV4cCI6MjA5ODU3MTA5NH0.ua9LKCdXgTP9cp48t_DGmHyixBqk4F0dJf424B20vec";

const MAX_TEXTS = 50; // толкова приема и DeepL в една заявка
const MAX_CHARS = 1000; // за един текст
const LANGUAGES = ["en", "de", "ru", "el", "ro", "tr", "fr", "it"]; // AVAILABLE_LANGUAGES в admin.js

// Базата проверява подписа и срока на токена и дали потребителят е администратор.
// Връща 200, 401 (няма валиден вход), 403 (не е администратор) или 503 (проверката не е възможна — тогава не се превежда).
async function checkAdmin(authorization) {
  if (!/^Bearer \S+$/.test(authorization || "")) return 401;
  try {
    const response = await fetch(`${SUPABASE_URL}/rest/v1/rpc/is_admin`, {
      method: "POST",
      headers: { "apikey": SUPABASE_ANON_KEY, "Authorization": authorization, "Content-Type": "application/json" },
      body: "{}",
      signal: AbortSignal.timeout(8000),
    });
    if (response.status === 401 || response.status === 403) return 401;
    if (!response.ok) return 503;
    return (await response.json()) === true ? 200 : 403;
  } catch (e) {
    return 503;
  }
}
const ADMIN_ERRORS = {
  401: "Влез отново в админ панела",
  403: "Само администратор може да превежда",
  503: "Входът не може да се провери в момента. Опитай пак след малко.",
};

function inputError(texts, targetLang) {
  if (!Array.isArray(texts) || texts.length === 0 || !targetLang) return "Липсват texts (масив) или targetLang";
  if (!LANGUAGES.includes(targetLang)) return "Непознат език";
  if (texts.length > MAX_TEXTS) return `Най-много ${MAX_TEXTS} текста наведнъж`;
  if (texts.some(x => typeof x !== "string")) return "texts трябва да съдържа само текстове";
  const long = texts.find(x => x.length > MAX_CHARS);
  if (long) return `Текстът „${long.slice(0, 40)}…“ е по-дълъг от ${MAX_CHARS} знака`;
  return null;
}

export default async function handler(req, res) {
  if (req.method !== "POST") {
    return res.status(405).json({ error: "Позволен е само POST" });
  }

  const access = await checkAdmin(req.headers.authorization);
  if (access !== 200) {
    return res.status(access).json({ error: ADMIN_ERRORS[access] });
  }

  const { texts, targetLang } = req.body || {};
  const problem = inputError(texts, targetLang);
  if (problem) {
    return res.status(400).json({ error: problem });
  }

  const apiKey = process.env.DEEPL_API_KEY;
  if (!apiKey) {
    return res.status(500).json({ error: "DEEPL_API_KEY не е зададен в Vercel environment variables" });
  }

  // Free акаунтите ползват друг адрес (api-free.deepl.com) от Pro (api.deepl.com)
  const apiUrl = apiKey.endsWith(":fx")
    ? "https://api-free.deepl.com/v2/translate"
    : "https://api.deepl.com/v2/translate";

  try {
    const response = await fetch(apiUrl, {
      method: "POST",
      headers: {
        "Authorization": `DeepL-Auth-Key ${apiKey}`,
        "Content-Type": "application/json",
      },
      body: JSON.stringify({
        text: texts,
        target_lang: targetLang.toUpperCase(),
        source_lang: "BG",
      }),
    });

    if (!response.ok) {
      const errText = await response.text();
      return res.status(response.status).json({ error: `DeepL грешка: ${errText}` });
    }

    const data = await response.json();
    const translations = data.translations.map(t => t.text);

    return res.status(200).json({ translations });
  } catch (e) {
    return res.status(500).json({ error: "Грешка при връзка с DeepL: " + e.message });
  }
}
