package com.alivewall.app.theming;

interface IShizukuShellService {
    void destroy() = 16777114;
    String runShell(String command) = 1;
    int getProcessUid() = 2;
    String applyFabricatedOverlay(in String[] resourceNames, in int[] argbColors) = 3;
    String clearFabricatedOverlay() = 4;
}
