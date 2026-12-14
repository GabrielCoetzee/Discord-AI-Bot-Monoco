# Lookups

Web search, Steam prices and weather: the tools that reach outside Discord. Rules that span features are in `ARCHITECTURE.md` at the repo root.

- **WebSearchTools** — `SearchWeb` (DuckDuckGo HTML scraping, no API key), `ReadWebPage` (HTML fetch + cleanup, 4000-char limit).
  Scraping means the layout can change under us, so **a failed scrape must never read as an empty result set**: a missing results container returns an explicit "search is not working" message telling the model not to guess, while DuckDuckGo's own `no-results` block returns a genuine "no results found". Conflating the two is what made a silently broken tool look like an empty internet. A keyed search API was tried and rejected — Brave now requires a card on file and caps the free credit at roughly 1,000 searches a month, which is not worth it here.
- **SteamTools** — `LookupSteamPrice` (Steam Store API). Passes a country code so Steam returns real regional pricing. **Never FX-convert a Steam price.** Regional prices are set independently, so converting by exchange rate invents a figure Steam would never charge. When Steam answers in a different currency than was requested — which happens because `CurrencyHelper.GetSteamCountryCode` falls back to `za` for unmapped currencies — report Steam's own currency and say so. `CurrencyHelper` deliberately has no exchange-rate helper; do not add one back.
- **WeatherTools** — `GetCurrentWeather`, `GetWeatherForecast` (Open-Meteo API, 1–7 day forecasts).
- **CurrencyHelper** — Static utility for price formatting and Steam country codes only.

### Testing

Tests cover CurrencyHelper, SteamTools, WeatherTools and WebSearchTools.
