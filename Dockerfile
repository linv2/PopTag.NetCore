# BnbEmu .NET 10 服务端镜像：多阶段构建，运行镜像只带发布产物与数据文件。
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props global.json ./
COPY src/BnbEmu.Server/BnbEmu.Server.csproj src/BnbEmu.Server/
RUN dotnet restore src/BnbEmu.Server/BnbEmu.Server.csproj
COPY src/ src/
RUN dotnet publish src/BnbEmu.Server/BnbEmu.Server.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app ./
# 数据文件与配置按仓库根布局放置，DataResource/ConfigLoader 以工作目录为根定位。
COPY data/ ./data/
COPY resource/ ./resource/
COPY Config.yaml ./
# 游戏 TCP 3838（EN）/3848（china）、passport 47611、UDP 中继 3839/3840-3847/4849。
EXPOSE 3838/tcp 3848/tcp 47611/tcp 3839/udp 4849/udp
EXPOSE 3840-3847/udp
# 存档 bnb.db 写在工作目录，建议挂卷持久化（见 docker-compose.yml）。
ENTRYPOINT ["dotnet", "BnbEmu.Server.dll"]
