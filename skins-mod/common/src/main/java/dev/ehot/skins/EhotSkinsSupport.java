package dev.ehot.skins;

import net.minecraft.client.MinecraftClient;
import net.minecraft.client.texture.NativeImage;
import net.minecraft.client.texture.NativeImageBackedTexture;
import net.minecraft.client.texture.TextureManager;
import net.minecraft.util.Identifier;

import java.io.ByteArrayInputStream;
import java.util.Map;
import java.util.Optional;
import java.util.concurrent.ConcurrentHashMap;

/**
 * Общая логика подмены скина (компилируется под обе версии игры — API совпадает):
 * кэш ник → Identifier текстуры, зарегистрированной в TextureManager.
 *
 * Вызывается ТОЛЬКО с render thread (из миксинов рендера игрока). Сеть дёргается
 * в фоне самим SkinResolver; на каждый вызов здесь — только чтение кэша + при
 * необходимости загрузка PNG в GL.
 */
public final class EhotSkinsSupport {

    private EhotSkinsSupport() {
    }

    // Зарегистрированные динамические текстуры: ключ — normalize(nick).
    private static final Map<String, Identifier> TEXTURES = new ConcurrentHashMap<>();
    // Текстуры, для которых регистрация не удалась — чтобы не падать каждый кадр.
    private static final Map<String, Long> FAILED = new ConcurrentHashMap<>();
    private static final long FAILED_RETRY_MS = 30_000;

    /** Возвращает свой Identifier скина игрока, либо null (использовать ванильный). */
    public static Identifier textureFor(String nick) {
        String key = normalize(nick);
        if (key.isEmpty()) {
            return null;
        }
        Identifier id = TEXTURES.get(key);
        if (id != null) {
            return id;
        }
        Long failedAt = FAILED.get(key);
        if (failedAt != null && System.currentTimeMillis() - failedAt < FAILED_RETRY_MS) {
            return null;
        }

        Optional<SkinResolver.SkinPng> cached = EhotSkinsClient.resolver().cached(nick);
        if (cached == null) {
            // Ещё не загружено — запускаем асинхронную загрузку, рендерим ванилью.
            EhotSkinsClient.resolver().resolve(nick);
            return null;
        }
        if (cached.isEmpty()) {
            return null; // отрицательный кэш (скина нет / API недоступен)
        }
        return register(key, cached.get());
    }

    /** "slim" либо "classic"; null — не менять. */
    public static String modelName(String nick) {
        String key = normalize(nick);
        Optional<SkinResolver.SkinPng> cached = EhotSkinsClient.resolver().cached(nick);
        if (cached == null || cached.isEmpty()) {
            if (cached == null) {
                EhotSkinsClient.resolver().resolve(nick);
            }
            return null;
        }
        return "slim".equalsIgnoreCase(cached.get().model()) ? "slim" : "classic";
    }

    public static boolean isSlim(String nick) {
        return "slim".equals(modelName(nick));
    }

    private static Identifier register(String key, SkinResolver.SkinPng skin) {
        try {
            NativeImage image;
            try (ByteArrayInputStream in = new ByteArrayInputStream(skin.png())) {
                image = NativeImage.read(in);
            }
            Identifier id = Identifier.of("ehot_skins", "skins/" + sanitize(key));
            TextureManager textures = MinecraftClient.getInstance().getTextureManager();
            // NativeImageBackedTexture есть и в 1.20.1, и в 1.21.1.
            textures.registerTexture(id, new NativeImageBackedTexture(image));
            TEXTURES.put(key, id);
            FAILED.remove(key);
            return id;
        } catch (Throwable t) {
            FAILED.put(key, System.currentTimeMillis());
            System.err.println("ehot-skins: не удалось зарегистрировать текстуру для " + key + ": " + t);
            return null;
        }
    }

    private static String sanitize(String key) {
        StringBuilder sb = new StringBuilder(key.length());
        for (int i = 0; i < key.length(); i++) {
            char c = key.charAt(i);
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.') {
                sb.append(c);
            } else {
                sb.append('_');
            }
        }
        return sb.toString();
    }

    private static String normalize(String nick) {
        return nick == null ? "" : nick.trim().toLowerCase(java.util.Locale.ROOT);
    }
}
