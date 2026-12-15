package com.laniakea.dashboard;

import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.KeyStore;
import java.util.Arrays;
import java.util.Base64;
import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

/** Pairing links are bearer secrets. Only save them under this application's
 * non-exportable AES key. If secure storage fails the session stays in RAM. */
final class Pairing {
    private static final String STORE="AndroidKeyStore";
    private static final String ALIAS="com.laniakea.dashboard.cloud.v1";
    private static final String MODE="AES/GCM/NoPadding";

    private static SecretKey key(boolean allowCreate)throws GeneralSecurityException,IOException {
        KeyStore keys=KeyStore.getInstance(STORE);
        keys.load(null);
        SecretKey key=(SecretKey)keys.getKey(ALIAS,null);
        if(key!=null)return key;
        if(!allowCreate)throw new GeneralSecurityException();
        KeyGenerator factory=KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES,STORE);
        factory.init(new KeyGenParameterSpec.Builder(ALIAS,KeyProperties.PURPOSE_ENCRYPT|KeyProperties.PURPOSE_DECRYPT)
            .setKeySize(256)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .build());
        return factory.generateKey();
    }

    static String seal(String address) throws GeneralSecurityException,IOException {
        if(!Cloud.valid(address))throw new GeneralSecurityException();
        Cipher cipher=Cipher.getInstance(MODE);
        cipher.init(Cipher.ENCRYPT_MODE,key(true));
        byte[] iv=cipher.getIV();
        if(iv.length!=12)throw new GeneralSecurityException();
        byte[] encrypted=cipher.doFinal(address.getBytes(StandardCharsets.UTF_8));
        byte[] packed=Arrays.copyOf(iv,iv.length+encrypted.length);
        System.arraycopy(encrypted,0,packed,iv.length,encrypted.length);
        return Base64.getEncoder().encodeToString(packed);
    }
    static String open(String saved) throws GeneralSecurityException,IOException {
        if(saved==null||saved.length()>400)throw new GeneralSecurityException();
        byte[] packed=Base64.getDecoder().decode(saved);
        if(packed.length<=28)throw new GeneralSecurityException();
        Cipher cipher=Cipher.getInstance(MODE);
        cipher.init(Cipher.DECRYPT_MODE,key(false),new GCMParameterSpec(128,packed,0,12));
        String value=new String(cipher.doFinal(packed,12,packed.length-12),StandardCharsets.UTF_8);
        if(!Cloud.valid(value))throw new GeneralSecurityException();
        return value;
    }
    static void forget() {
        try{
            KeyStore keys=KeyStore.getInstance(STORE);
            keys.load(null);
            keys.deleteEntry(ALIAS);
        }catch(Exception ignored){ /* Preferences and cached ciphertext are already gone. */ }
    }
}
