# Image để chạy DigitalVault.API trên Render (Render không có runtime .NET sẵn nên dùng Docker)

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Chép file csproj trước để lớp restore được cache khi chỉ sửa code
COPY global.json ./
COPY DigitalVault.API/DigitalVault.API.csproj DigitalVault.API/
COPY DigitalVault.BLL/DigitalVault.BLL.csproj DigitalVault.BLL/
COPY DigitalVault.DAL/DigitalVault.DAL.csproj DigitalVault.DAL/
RUN dotnet restore DigitalVault.API/DigitalVault.API.csproj

COPY DigitalVault.API/ DigitalVault.API/
COPY DigitalVault.BLL/ DigitalVault.BLL/
COPY DigitalVault.DAL/ DigitalVault.DAL/
RUN dotnet publish DigitalVault.API/DigitalVault.API.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app ./

# Thư mục App_Data ghi được cho tài khoản không phải root (khoá bảo vệ dữ liệu của luồng Google lưu ở đây).
# Tài liệu đã nằm trong PostgreSQL nên không phụ thuộc ổ đĩa này
RUN mkdir -p /app/App_Data && chown -R app:app /app/App_Data
USER app

ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 10000

# Render cấp cổng qua biến PORT (mặc định 10000)
CMD ["sh", "-c", "ASPNETCORE_URLS=http://0.0.0.0:${PORT:-10000} exec dotnet DigitalVault.API.dll"]
