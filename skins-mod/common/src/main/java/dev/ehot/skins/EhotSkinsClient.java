package dev.ehot.skins;

import net.fabricmc.api.ClientModInitializer;

/**
 * Точка входа клиентской стороны. Сети в конструкторе не дёргаем —
 * всё лениво при первом рендере игрока с ником.
 */
public final class EhotSkinsClient implements ClientModInitializer {

    private static EhotSkinsConfig config;
    private static SkinResolver resolver;

    @Override
    public void onInitializeClient() {
        config = EhotSkinsConfig.load();
        resolver = new SkinResolver(config);
        System.out.println("ehot-skins: загружен (api=" + config.apiBase
                + ", mojangFallback=" + config.mojangFallback + ")");
    }

    public static SkinResolver resolver() {
        if (resolver == null) {
            // Раннее обращение до onInitializeClient — поднимаем на умолчаниях.
            config = EhotSkinsConfig.load();
            resolver = new SkinResolver(config);
        }
        return resolver;
    }

    public static EhotSkinsConfig config() {
        if (config == null) {
            resolver();
        }
        return config;
    }
}
