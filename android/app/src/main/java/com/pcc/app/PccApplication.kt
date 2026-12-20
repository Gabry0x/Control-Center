package com.pcc.app

import android.app.Application
import kotlinx.coroutines.launch

class PccApplication : Application() {
    lateinit var container: AppContainer
        private set

    override fun onCreate() {
        super.onCreate()
        container = AppContainer(this)
        container.push.start() // before a notification that woke the app is handled
        container.scope.launch { container.start() }
    }
}
