package com.pcc.app

import android.app.Application
import kotlinx.coroutines.launch

class PccApplication : Application() {
    lateinit var container: AppContainer
        private set

    override fun onCreate() {
        super.onCreate()
        container = AppContainer(this)
        container.scope.launch { container.start() }
    }
}
