package com.supermalaab.app;

import android.webkit.CookieManager;
import com.getcapacitor.BridgeActivity;

public class MainActivity extends BridgeActivity {
    /**
     * The sign-in cookie lives in the WebView's cookie store, which writes to disk only now and then. When Android
     * closes the app soon after a sign-in (or after the server renewed the cookie), the new cookie was lost and the
     * person found themselves signed out. Writing the store whenever the app goes to the background keeps it.
     */
    @Override
    public void onPause() {
        super.onPause();
        CookieManager.getInstance().flush();
    }

    @Override
    public void onStop() {
        super.onStop();
        CookieManager.getInstance().flush();
    }
}
