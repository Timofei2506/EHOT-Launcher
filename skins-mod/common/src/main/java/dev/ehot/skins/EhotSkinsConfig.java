package dev.ehot.skins;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import net.fabricmc.loader.api.FabricLoader;

import java.io.IOException;
import java.io.Reader;
import java.io.Writer;
import java.nio.file.Files;
import java.nio.file.Path;

/** Конфиг мода: config/ehot-skins.json. Создаётся с умолчанииями при первом запуске. */
public final class EhotSkinsConfig {
    /** Базовый URL skin API EHOT (edge function). */
    public String apiBase = "https://rhrtkrxpgamqegijhcwx.supabase.co/functions/v1/ehot-skins";
    /** Если у EHOT скина нет — пробуем Mojang по нику (публичные API Mojang, без авторизации). */
    public boolean mojangFallback = true;
    /** Таймаут сетевых запросов, мс. */
    public int timeoutMs = 6000;
    /** Сколько кэшировать отрицательный результат (скина нет / сеть недоступна), секунд. */
    public int negativeCacheSeconds = 600;
    /** Сколько кэшировать найденный скин (сек). */
    public int cacheSeconds = 1800;

    private static final Gson GSON = new GsonBuilder().setPrettyPrinting().create();

    public static EhotSkinsConfig load() {
        Path file = FabricLoader.getInstance().getConfigDir().resolve("ehot-skins.json");
        EhotSkinsConfig cfg = null;
        if (Files.exists(file)) {
            try (Reader reader = Files.newBufferedReader(file)) {
                cfg = GSON.fromJson(reader, EhotSkinsConfig.class);
            } catch (Exception e) {
                // Битый конфиг не должен ронять игру: пишем умолчания поверх.
                System.err.println("ehot-skins: конфиг не прочитан (" + e + "), беру умолчания");
            }
        }
        if (cfg == null) {
            cfg = new EhotSkinsConfig();
            try (Writer writer = Files.newBufferedWriter(file)) {
                GSON.toJson(cfg, writer);
            } catch (IOException e) {
                System.err.println("ehot-skins: конфиг не записан: " + e);
            }
        }
        return cfg;
    }
}
