package dev.ehot.skins;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;

import java.net.URI;
import java.net.URLEncoder;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.time.Instant;
import java.util.Base64;
import java.util.Optional;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.ConcurrentHashMap;

/**
 * Резолвинг скина по нику:
 *   1) EHOT skin API (PNG байтами, заголовок x-ehot-skin-model);
 *   2) Mojang: api.mojang.com (ник → uuid) → sessionserver.mojang.com (uuid → textures) → PNG текстуры.
 *
 * Всё асинхронно, с кэшем (и положительным, и отрицательным): Mojang API ограничен по
 * запросам, и рендер не должен ждать сеть — resolve() отдаёт кэш сразу, а сеть
 * дёргает в фоне.
 */
public final class SkinResolver {

    public record SkinPng(byte[] png, String model) { }

    private static final class Cached {
        final SkinPng skin;          // null — отрицательный кэш
        final Instant expiresAt;

        Cached(SkinPng skin, Instant expiresAt) {
            this.skin = skin;
            this.expiresAt = expiresAt;
        }
    }

    private final EhotSkinsConfig config;
    private final HttpClient http;
    private final ConcurrentHashMap<String, Cached> cache = new ConcurrentHashMap<>();
    // Не запускать двойную загрузку по одному нику.
    private final ConcurrentHashMap<String, CompletableFuture<Optional<SkinPng>>> inFlight = new ConcurrentHashMap<>();

    public SkinResolver(EhotSkinsConfig config) {
        this.config = config;
        this.http = HttpClient.newBuilder()
                .followRedirects(HttpClient.Redirect.NORMAL)
                .connectTimeout(Duration.ofMillis(config.timeoutMs))
                .build();
    }

    /** Кэшированный результат, если он есть и свежий; null — надо грузить. */
    public Optional<SkinPng> cached(String nick) {
        Cached c = cache.get(normalize(nick));
        if (c == null) {
            return null;
        }
        if (c.expiresAt.isBefore(Instant.now())) {
            cache.remove(normalize(nick));
            return null;
        }
        return Optional.ofNullable(c.skin);
    }

    /** Асинхронный резолвинг (кэш → EHOT → Mojang). Никогда не бросает. */
    public CompletableFuture<Optional<SkinPng>> resolve(String nick) {
        String key = normalize(nick);
        if (key.isEmpty()) {
            return CompletableFuture.completedFuture(Optional.empty());
        }
        Cached c = cache.get(key);
        if (c != null && !c.expiresAt.isBefore(Instant.now())) {
            return CompletableFuture.completedFuture(Optional.ofNullable(c.skin));
        }
        return inFlight.computeIfAbsent(key, k ->
                fetchEhot(k).thenCompose(e -> e.isPresent() ?
                                CompletableFuture.completedFuture(e) : fetchMojang(k))
                        .exceptionally(ex -> Optional.empty())
                        .whenComplete((result, ex) -> {
                            Instant expiry = Instant.now().plusSeconds(
                                    result != null && result.isPresent() ? config.cacheSeconds : config.negativeCacheSeconds);
                            cache.put(k, new Cached(result == null ? null : result.orElse(null), expiry));
                            inFlight.remove(k);
                        }));
    }

    private CompletableFuture<Optional<SkinPng>> fetchEhot(String nick) {
        String url = trimTrailingSlash(config.apiBase) + "/skin/" + URLEncoder.encode(nick, StandardCharsets.UTF_8);
        HttpRequest req = request(url);
        return http.sendAsync(req, HttpResponse.BodyHandlers.ofByteArray())
                .thenApply(resp -> {
                    if (resp.statusCode() == 200 && resp.body().length > 0) {
                        String model = resp.headers().firstValue("x-ehot-skin-model").orElse("classic");
                        return Optional.of(new SkinPng(resp.body(), model.equalsIgnoreCase("slim") ? "slim" : "classic"));
                    }
                    return Optional.<SkinPng>empty();
                })
                .exceptionally(ex -> Optional.empty());
    }

    private CompletableFuture<Optional<SkinPng>> fetchMojang(String nick) {
        if (!config.mojangFallback) {
            return CompletableFuture.completedFuture(Optional.empty());
        }
        String profileUrl = "https://api.mojang.com/users/profiles/minecraft/"
                + URLEncoder.encode(nick, StandardCharsets.UTF_8);
        return http.sendAsync(request(profileUrl), HttpResponse.BodyHandlers.ofString())
                .thenCompose(resp -> {
                    if (resp.statusCode() != 200 || resp.body().isBlank()) {
                        return CompletableFuture.completedFuture(Optional.<SkinPng>empty());
                    }
                    try {
                        JsonObject json = JsonParser.parseString(resp.body()).getAsJsonObject();
                        JsonElement id = json.get("id");
                        if (id == null) {
                            return CompletableFuture.completedFuture(Optional.<SkinPng>empty());
                        }
                        return fetchMojangTextures(id.getAsString());
                    } catch (Exception e) {
                        return CompletableFuture.completedFuture(Optional.<SkinPng>empty());
                    }
                })
                .exceptionally(ex -> Optional.empty());
    }

    private CompletableFuture<Optional<SkinPng>> fetchMojangTextures(String uuid) {
        String url = "https://sessionserver.mojang.com/session/minecraft/profile/" + uuid + "?unsigned=false";
        return http.sendAsync(request(url), HttpResponse.BodyHandlers.ofString())
                .thenCompose(resp -> {
                    if (resp.statusCode() != 200 || resp.body().isBlank()) {
                        return CompletableFuture.completedFuture(Optional.<SkinPng>empty());
                    }
                    try {
                        JsonObject json = JsonParser.parseString(resp.body()).getAsJsonObject();
                        for (JsonElement el : json.getAsJsonArray("properties")) {
                            JsonObject prop = el.getAsJsonObject();
                            if (!"textures".equals(prop.get("name").getAsString())) {
                                continue;
                            }
                            String decoded = new String(
                                    Base64.getDecoder().decode(prop.get("value").getAsString()),
                                    StandardCharsets.UTF_8);
                            JsonObject textures = JsonParser.parseString(decoded).getAsJsonObject()
                                    .getAsJsonObject("textures");
                            if (textures == null || !textures.has("SKIN")) {
                                return CompletableFuture.completedFuture(Optional.<SkinPng>empty());
                            }
                            JsonObject skin = textures.getAsJsonObject("SKIN");
                            String model = "classic";
                            if (skin.has("metadata")) {
                                JsonElement m = skin.getAsJsonObject("metadata").get("model");
                                if (m != null && "slim".equalsIgnoreCase(m.getAsString())) {
                                    model = "slim";
                                }
                            }
                            return downloadTexture(skin.get("url").getAsString(), model);
                        }
                        return CompletableFuture.completedFuture(Optional.<SkinPng>empty());
                    } catch (Exception e) {
                        return CompletableFuture.completedFuture(Optional.<SkinPng>empty());
                    }
                })
                .exceptionally(ex -> Optional.empty());
    }

    private CompletableFuture<Optional<SkinPng>> downloadTexture(String url, String model) {
        return http.sendAsync(request(url), HttpResponse.BodyHandlers.ofByteArray())
                .thenApply(resp -> resp.statusCode() == 200 && resp.body().length > 0
                        ? Optional.of(new SkinPng(resp.body(), model))
                        : Optional.<SkinPng>empty())
                .exceptionally(ex -> Optional.empty());
    }

    private HttpRequest request(String url) {
        return HttpRequest.newBuilder(URI.create(url))
                .timeout(Duration.ofMillis(Math.max(1000, config.timeoutMs)))
                .header("User-Agent", "EHOT-Skins/1.0 (+https://github.com/Timofei2506/EHOT-Launcher)")
                .header("Accept", "application/json, image/png, */*")
                .GET()
                .build();
    }

    private static String normalize(String nick) {
        return nick == null ? "" : nick.trim().toLowerCase(java.util.Locale.ROOT);
    }

    private static String trimTrailingSlash(String s) {
        String t = s.trim();
        while (t.endsWith("/")) {
            t = t.substring(0, t.length() - 1);
        }
        return t;
    }
}
