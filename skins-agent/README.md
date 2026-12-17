# EHOT Skin System

Клиентская интеграция скинов EHOT для обычных Minecraft-профилей. Она работает без Fabric,
Forge или NeoForge-мода: лаунчер подключает небольшой Java-agent к процессу игры.

## Поведение

- Перед запуском лаунчер копирует agent в собственный кэш и добавляет `-javaagent` к аргументам Java.
- Agent перехватывает `YggdrasilMinecraftSessionService` в Authlib 6/7.
- По имени игрока он делает `HEAD` запрос к EHOT Skin API. Если EHOT-скин найден, клиент получает
  текстуру и модель через тот же API.
- Если скина нет или запрос не удался, остаются текстуры, полученные обычным путём.
- Положительный ответ кэшируется на пять минут, отрицательный — на одну минуту.

Для поиска скина ник игрока в Minecraft должен совпадать с ником аккаунта EHOT, на который загружен
скин. API публичный, учётные данные в Minecraft-процесс не передаются.

## Сборка

В GitHub Actions `skins-agent/build.sh` компилирует Java 8-compatible agent и упаковывает
Byte Buddy внутрь JAR. Затем workflow передаёт JAR в .NET-сборки как ресурс лаунчера.

```bash
bash skins-agent/build.sh skins-agent/build/ehot-skin-agent.jar
```

Agent поддерживает старый `getTextures` API Authlib 4.0.43 и новый `getPackedTextures` /
`unpackTextures` API Authlib 6.0.54 и 7.0.61. Эти версии используются, в частности, Minecraft 1.20.1,
1.21.1 и 1.21.11. Реальный запуск vanilla-клиента и показ скинов между двумя компьютерами требуют
проверки на игровых системах.
