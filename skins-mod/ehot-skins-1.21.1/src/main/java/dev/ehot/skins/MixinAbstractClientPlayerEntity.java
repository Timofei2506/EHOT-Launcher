package dev.ehot.skins;

import net.minecraft.client.network.AbstractClientPlayerEntity;
import net.minecraft.client.util.SkinTextures;
import net.minecraft.util.Identifier;
import org.spongepowered.asm.mixin.Mixin;
import org.spongepowered.asm.mixin.injection.At;
import org.spongepowered.asm.mixin.injection.Inject;
import org.spongepowered.asm.mixin.injection.callback.CallbackInfoReturnable;

/**
 * 1.21.x: подменяем текстуру (и модель wide/slim) в возвращённом SkinTextures.
 * Cape/elytra остаются ванильными (мы их не резолвим).
 */
@Mixin(AbstractClientPlayerEntity.class)
public abstract class MixinAbstractClientPlayerEntity {

    @Inject(method = "getSkinTextures", at = @At("RETURN"), cancellable = true)
    private void ehotSkins$overrideSkinTextures(CallbackInfoReturnable<SkinTextures> cir) {
        SkinTextures original = cir.getReturnValue();
        AbstractClientPlayerEntity self = (AbstractClientPlayerEntity) (Object) this;
        String name = self.getGameProfile() != null ? self.getGameProfile().getName() : null;
        if (name == null) {
            return;
        }
        Identifier custom = EhotSkinsSupport.textureFor(name);
        if (custom == null) {
            return; // ванильный скин / ещё грузится / отрицательный кэш
        }
        SkinTextures.Model model = EhotSkinsSupport.isSlim(name) ? SkinTextures.Model.SLIM : SkinTextures.Model.WIDE;
        cir.setReturnValue(new SkinTextures(
                custom,
                original.textureUrl(),
                original.capeTexture(),
                original.elytraTexture(),
                model,
                original.secure()));
    }
}
