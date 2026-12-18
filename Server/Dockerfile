# 游戏服务器镜像（docs/Deploy.md）。不在镜像里编译：tools/deploy-server.ps1 在本机 dotnet publish，
# 把产物和这个文件一起传到服务器，再在服务器上 docker build（只复制文件，1G 内存的机器也没问题）。
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY app/ ./

# 数据都在挂载的宿主机目录里：重新部署不丢数据
ENV ASPNETCORE_URLS=http://0.0.0.0:5294 \
    ASPNETCORE_ENVIRONMENT=Production \
    ConnectionStrings__Db="Data Source=/data/dicetycoon.db" \
    Server__LogFile=/logs/server-.log \
    Server__HotUpdateRoot=/hotupdate \
    TZ=Asia/Shanghai

EXPOSE 5294
# 用官方镜像自带的非 root 用户 app（UID 1654）运行；宿主机的 data、logs 目录由部署脚本授权给这个 UID
USER $APP_UID
ENTRYPOINT ["dotnet", "Server.dll"]
