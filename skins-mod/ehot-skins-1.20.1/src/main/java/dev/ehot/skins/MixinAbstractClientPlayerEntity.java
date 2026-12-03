package dev.ehot.skins;

import net.minecraft.client.network.AbstractClientPlayerEntity;
import net.minecraft.util.Identifier;
import org.spongepowered.asm.mixin.Mixin;
import org.spongepowered.asm.mixin.injection.At;
import org.spongepowered.asm.mixin.injection.Inject;
import org.spongepowered.asm.mixin.injection.callback.CallbackInfoReturnable;

/**
 * 1.20.1: подменяем getSkinTexture()/getModel()/hasSkinTexture().
 * Модель меняем только на "slim" (ваниль понимает именно это значение);
 * для wide возвращаем ванильное значение как есть.
 */
@Mixin(AbstractClientPlayerEntity.class)
public abstract class MixinAbstractClientPlayerEntity {

    @Inject(method = "getSkinTexture", at = @At("RETURN"), cancellable = true)
    private void ehotSkins$getSkinTexture(CallbackInfoReturnable<Identifier> cir) {
        Identifier custom = customSkin();
        if (custom != null) {
            cir.setReturnValue(custom);
        }
    }

    @Inject(method = "getModel", at = @At("RETURN"), cancellable = true)
    private void ehotSkins$getModel(CallbackInfoReturnable<String> cir) {
        String name = profileName();
        if (name != null && EhotSkinsSupport.isSlim(name)) {
            cir.setReturnValue("slim");
        }
    }

    @Inject(method = "hasSkinTexture", at = @At("RETURN"), cancellable = true)
    private void ehotSkins$hasSkinTexture(CallbackInfoReturnable<Boolean> cir) {
        if (!cir.getReturnValueZ() && customSkin() != null) {
            cir.setReturnValue(Boolean.TRUE);
        }
    }

    private Identifier customSkin() {
        String name = profileName();
        return name == null ? null : EhotSkinsSupport.textureFor(name);
    }

    private String profileName() {
        AbstractClientPlayerEntity self = (AbstractClientPlayerEntity) (Object) this;
        return self.getGameProfile() != null ? self.getGameProfile().getName() : null;
    }
}
