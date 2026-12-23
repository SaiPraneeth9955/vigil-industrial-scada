# Interlock OPC UA interface v1

The included [contract](opcua-interface-v1.json) is the exact Git blob from Interlock release commit `3776efdefaa52c546abb54237c65f2b7d3b9aaad`. The local clone was used to extract the bytes and the GitHub remote HEAD was independently observed at the same SHA.

SHA-256 `65F798A132E52EA120194DF4ACF5E43E361330CCAADE0665D54DF1F26040C646`.

Vigil checks the digest at startup. It discovers at `opc.tcp://127.0.0.1:4840`, accepts anonymous SecurityPolicy None, pins the session transport address to numeric loopback and checks namespace, exact NodeIds, scalar types and access attributes before transitioning online. Discovery must be repeated for each new session. Application cookies authorize local Vigil actions. The OPC UA simulation uses anonymous sessions.

- [Published contract](https://github.com/SaiPraneeth9955/interlock-industrial-control/blob/3776efdefaa52c546abb54237c65f2b7d3b9aaad/contracts/opcua-interface-v1.json)
- [Independent C# fixture](https://github.com/SaiPraneeth9955/interlock-industrial-control/tree/3776efdefaa52c546abb54237c65f2b7d3b9aaad/interop/dotnet)
- [Startup documentation](https://github.com/SaiPraneeth9955/interlock-industrial-control/blob/3776efdefaa52c546abb54237c65f2b7d3b9aaad/README.md)
- [C++ server implementation](https://github.com/SaiPraneeth9955/interlock-industrial-control/blob/3776efdefaa52c546abb54237c65f2b7d3b9aaad/src/server.cpp)
