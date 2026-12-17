package dev.ehot.skins.agent;

import java.lang.instrument.Instrumentation;

import net.bytebuddy.agent.builder.AgentBuilder;
import net.bytebuddy.asm.Advice;
import net.bytebuddy.implementation.bytecode.assign.Assigner;

import static net.bytebuddy.matcher.ElementMatchers.named;
import static net.bytebuddy.matcher.ElementMatchers.takesArguments;

public final class EhotSkinAgent {
    private static final String SESSION_SERVICE =
        "com.mojang.authlib.yggdrasil.YggdrasilMinecraftSessionService";

    private EhotSkinAgent() {
    }

    public static void premain(String arguments, Instrumentation instrumentation) {
        try {
            new AgentBuilder.Default()
                .with(AgentBuilder.RedefinitionStrategy.RETRANSFORMATION)
                .with(AgentBuilder.Listener.StreamWriting.toSystemError().withErrorsOnly())
                .type(named(SESSION_SERVICE))
                .transform((builder, type, classLoader, module, protectionDomain) -> builder
                    .visit(Advice.to(PackedTexturesAdvice.class)
                        .on(named("getPackedTextures").and(takesArguments(1))))
                    .visit(Advice.to(UnpackTexturesAdvice.class)
                        .on(named("unpackTextures").and(takesArguments(1))))
                    .visit(Advice.to(LegacyTexturesAdvice.class)
                        .on(named("getTextures").and(takesArguments(2)))))
                .installOn(instrumentation);
            System.err.println("EHOT Skin System: Authlib skin lookup hooked.");
        } catch (Throwable error) {
            System.err.println("EHOT Skin System: unable to attach (" + error.getClass().getSimpleName() + ").");
        }
    }

    public static final class PackedTexturesAdvice {
        @Advice.OnMethodExit(suppress = Throwable.class)
        public static void exit(
            @Advice.Argument(0) Object profile,
            @Advice.Return(readOnly = false, typing = Assigner.Typing.DYNAMIC) Object packedTextures
        ) {
            Object replacement = EhotSkinLookup.packedTexturesFor(profile, packedTextures);
            if (replacement != null) {
                packedTextures = replacement;
            }
        }
    }

    public static final class UnpackTexturesAdvice {
        @Advice.OnMethodEnter(skipOn = Advice.OnNonDefaultValue.class, suppress = Throwable.class)
        public static Object enter(@Advice.Argument(0) Object packedTextures) {
            return EhotSkinLookup.unpackEhotTextures(packedTextures);
        }

        @Advice.OnMethodExit(suppress = Throwable.class)
        public static void exit(
            @Advice.Enter Object replacement,
            @Advice.Return(readOnly = false, typing = Assigner.Typing.DYNAMIC) Object textures
        ) {
            if (replacement != null) {
                textures = replacement;
            }
        }
    }

    public static final class LegacyTexturesAdvice {
        @Advice.OnMethodEnter(skipOn = Advice.OnNonDefaultValue.class, suppress = Throwable.class)
        public static Object enter(@Advice.Argument(0) Object profile) {
            return EhotSkinLookup.legacyTexturesFor(profile);
        }

        @Advice.OnMethodExit(suppress = Throwable.class)
        public static void exit(
            @Advice.Enter Object replacement,
            @Advice.Return(readOnly = false, typing = Assigner.Typing.DYNAMIC) Object textures
        ) {
            if (replacement != null) {
                textures = replacement;
            }
        }
    }
}
