package dev.ehot.skins.agent;

import java.lang.reflect.Constructor;
import java.net.HttpURLConnection;
import java.net.URL;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.util.Base64;
import java.util.Collections;
import java.util.HashMap;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;

public final class EhotSkinLookup {
    private static final String API_BASE =
        "https://rhrtkrxpgamqegijhcwx.supabase.co/functions/v1/ehot-skins/skin/";
    private static final String MARKER = "ehot-skin-v1:";
    private static final long POSITIVE_TTL_MS = 300_000L;
    private static final long NEGATIVE_TTL_MS = 60_000L;
    private static final ConcurrentHashMap<String, SkinCheck> CACHE = new ConcurrentHashMap<String, SkinCheck>();

    private EhotSkinLookup() {
    }

    public static Object packedTexturesFor(Object profile, Object original) {
        if (profile == null) {
            return null;
        }

        try {
            String name = profileName(profile);
            if (!isValidName(name)) {
                return null;
            }

            SkinCheck skin = lookup(name);
            if (skin == null) {
                return null;
            }

            String textureUrl = textureUrl(name, skin);
            String payload = skin.model + "\n" + textureUrl;
            String value = MARKER + Base64.getUrlEncoder().withoutPadding()
                .encodeToString(payload.getBytes(StandardCharsets.UTF_8));

            ClassLoader loader = profile.getClass().getClassLoader();
            Class<?> propertyType = Class.forName("com.mojang.authlib.properties.Property", true, loader);
            Constructor<?> constructor = propertyType.getConstructor(String.class, String.class);
            return constructor.newInstance("textures", value);
        } catch (Throwable ignored) {
            return null;
        }
    }

    public static Object legacyTexturesFor(Object profile) {
        if (profile == null) {
            return null;
        }

        try {
            String name = profileName(profile);
            if (!isValidName(name)) {
                return null;
            }

            SkinCheck skin = lookup(name);
            if (skin == null) {
                return null;
            }

            ClassLoader loader = profile.getClass().getClassLoader();
            Class<?> textureType = Class.forName(
                "com.mojang.authlib.minecraft.MinecraftProfileTexture", true, loader);
            Class<?> textureKind = Class.forName(
                "com.mojang.authlib.minecraft.MinecraftProfileTexture$Type", true, loader);
            Object skinType = enumValue(textureKind, "SKIN");
            Object texture = createTexture(textureType, textureUrl(name, skin), skin.model);
            Map<Object, Object> textures = new HashMap<Object, Object>();
            textures.put(skinType, texture);
            return textures;
        } catch (Throwable ignored) {
            return null;
        }
    }

    public static Object unpackEhotTextures(Object packedTextures) {
        if (packedTextures == null) {
            return null;
        }

        try {
            String value = propertyValue(packedTextures);
            if (value == null || !value.startsWith(MARKER)) {
                return null;
            }

            byte[] bytes = Base64.getUrlDecoder().decode(value.substring(MARKER.length()));
            String[] payload = new String(bytes, StandardCharsets.UTF_8).split("\n", 2);
            if (payload.length != 2) {
                return null;
            }

            String model = "slim".equalsIgnoreCase(payload[0]) ? "slim" : "classic";
            ClassLoader loader = packedTextures.getClass().getClassLoader();
            Class<?> textureType = Class.forName(
                "com.mojang.authlib.minecraft.MinecraftProfileTexture", true, loader);
            Class<?> signatureState = Class.forName(
                "com.mojang.authlib.SignatureState", true, loader);
            Class<?> profileTextures = Class.forName(
                "com.mojang.authlib.minecraft.MinecraftProfileTextures", true, loader);

            Object skin = createTexture(textureType, payload[1], model);
            Object signature = enumValue(signatureState, "UNSIGNED");
            Constructor<?> resultConstructor = profileTextures.getConstructor(
                textureType, textureType, textureType, signatureState);
            return resultConstructor.newInstance(skin, null, null, signature);
        } catch (Throwable ignored) {
            return null;
        }
    }

    private static Object createTexture(Class<?> textureType, String url, String model) throws Exception {
        Constructor<?> constructor = textureType.getConstructor(String.class, Map.class);
        Map<String, String> metadata = "slim".equals(model)
            ? Collections.singletonMap("model", "slim")
            : Collections.<String, String>emptyMap();
        return constructor.newInstance(url, metadata);
    }

    private static String textureUrl(String name, SkinCheck skin) throws Exception {
        return API_BASE + encodePathSegment(name) + "?model=" + skin.model;
    }

    private static SkinCheck lookup(String name) {
        String key = name.toLowerCase(java.util.Locale.ROOT);
        long now = System.currentTimeMillis();
        SkinCheck cached = CACHE.get(key);
        if (cached != null && cached.expiresAt > now) {
            return cached.found ? cached : null;
        }

        SkinCheck result = checkSkin(name);
        CACHE.put(key, result);
        return result.found ? result : null;
    }

    private static SkinCheck checkSkin(String name) {
        HttpURLConnection connection = null;
        try {
            URL url = new URL(API_BASE + encodePathSegment(name));
            connection = (HttpURLConnection) url.openConnection();
            connection.setRequestMethod("HEAD");
            connection.setConnectTimeout(1_500);
            connection.setReadTimeout(2_500);
            connection.setInstanceFollowRedirects(true);
            connection.setRequestProperty("User-Agent", "EHOT-Skin-Agent/1.0");
            int status = connection.getResponseCode();
            if (status != HttpURLConnection.HTTP_OK) {
                return new SkinCheck(false, "classic", System.currentTimeMillis() + NEGATIVE_TTL_MS);
            }

            String model = connection.getHeaderField("x-ehot-skin-model");
            model = "slim".equalsIgnoreCase(model) ? "slim" : "classic";
            return new SkinCheck(true, model, System.currentTimeMillis() + POSITIVE_TTL_MS);
        } catch (Exception ignored) {
            return new SkinCheck(false, "classic", System.currentTimeMillis() + NEGATIVE_TTL_MS);
        } finally {
            if (connection != null) {
                connection.disconnect();
            }
        }
    }

    private static String profileName(Object profile) throws Exception {
        try {
            return String.valueOf(profile.getClass().getMethod("getName").invoke(profile));
        } catch (NoSuchMethodException ignored) {
            return String.valueOf(profile.getClass().getMethod("name").invoke(profile));
        }
    }

    private static String propertyValue(Object property) throws Exception {
        try {
            return String.valueOf(property.getClass().getMethod("value").invoke(property));
        } catch (NoSuchMethodException ignored) {
            return String.valueOf(property.getClass().getMethod("getValue").invoke(property));
        }
    }

    @SuppressWarnings({"rawtypes", "unchecked"})
    private static Object enumValue(Class<?> enumType, String name) {
        return Enum.valueOf((Class<? extends Enum>) enumType.asSubclass(Enum.class), name);
    }

    private static boolean isValidName(String name) {
        return name != null && name.matches("[A-Za-z0-9_]{1,32}");
    }

    private static String encodePathSegment(String value) throws Exception {
        return URLEncoder.encode(value, "UTF-8").replace("+", "%20");
    }

    private static final class SkinCheck {
        private final boolean found;
        private final String model;
        private final long expiresAt;

        private SkinCheck(boolean found, String model, long expiresAt) {
            this.found = found;
            this.model = model;
            this.expiresAt = expiresAt;
        }
    }
}
