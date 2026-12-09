using System.Security.Cryptography;
using System.Text;
using DigitalVault.API.Controllers;
using DigitalVault.BLL.DTOs;
using DigitalVault.BLL.Services;
using DigitalVault.DAL.Context;
using DigitalVault.DAL.Entities;
using DigitalVault.DAL.Repositories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace DigitalVault.Tests;

public class SigningKeyTests
{
    private readonly DbContextOptions<DigitalVaultDbContext> _dbContextOptions;
    private readonly DigitalVaultDbContext _dbContext;
    private readonly ISigningKeyRepository _signingKeyRepository;
    private readonly Mock<ICurrentUserService> _currentUserServiceMock;
    private readonly Mock<ILogger<SigningKeyService>> _loggerMock;
    private readonly ISigningKeyService _signingKeyService;
    private readonly SigningKeysController _controller;

    public SigningKeyTests()
    {
        // Setup in-memory database
        _dbContextOptions = new DbContextOptionsBuilder<DigitalVaultDbContext>()
            .UseInMemoryDatabase(databaseName: $"TestDb_{Guid.NewGuid()}")
            .Options;

        _dbContext = new DigitalVaultDbContext(_dbContextOptions);
        
        // Initialize database with test data
        InitializeDatabase();

        // Setup dependencies
        _signingKeyRepository = new SigningKeyRepository(_dbContext);
        
        _currentUserServiceMock = new Mock<ICurrentUserService>();
        _loggerMock = new Mock<ILogger<SigningKeyService>>();
        
        _signingKeyService = new SigningKeyService(
            _signingKeyRepository,
            _currentUserServiceMock.Object,
            _loggerMock.Object);
        
        _controller = new SigningKeysController(_signingKeyService);
    }

    private void InitializeDatabase()
    {
        _dbContext.Database.EnsureDeleted();
        _dbContext.Database.EnsureCreated();

        // Add test users
        var users = new[]
        {
            new User { UserId = 1, Email = "user1@test.com", FullName = "User 1", Status = "Active" },
            new User { UserId = 2, Email = "user2@test.com", FullName = "User 2", Status = "Active" }
        };

        _dbContext.Users.AddRange(users);
        _dbContext.SaveChanges();
    }

    [Fact]
    public async Task RegisterValidKey_ShouldReturnCreated()
    {
        // Arrange
        var userId = 1;
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(userId);
        
        var publicKeyPem = GenerateTestRsaPublicKey(2048);

        var request = new CreateSigningKeyRequestDto
        {
            PublicKeyPem = publicKeyPem
        };

        // Act
        var result = await _signingKeyService.RegisterKeyAsync(request);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(publicKeyPem, result.PublicKeyPem);
        Assert.True(result.KeyId > 0);
    }

    [Fact]
    public async Task RegisterKey_WithInvalidFormat_ShouldThrowBadRequest()
    {
        // Arrange
        var userId = 1;
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(userId);
        
        var invalidKey = "NOT_A_VALID_PUBLIC_KEY";

        var request = new CreateSigningKeyRequestDto
        {
            PublicKeyPem = invalidKey
        };

        // Act & Assert
        await Assert.ThrowsAsync<BadRequestException>(() => 
            _signingKeyService.RegisterKeyAsync(request));
    }

    [Fact]
    public async Task RegisterKey_WithPrivateKey_ShouldThrowBadRequest()
    {
        // Arrange
        var userId = 1;
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(userId);
        
        var privateKey = GenerateTestRsaPrivateKey(2048);

        var request = new CreateSigningKeyRequestDto
        {
            PublicKeyPem = privateKey
        };

        // Act & Assert
        await Assert.ThrowsAsync<BadRequestException>(() => 
            _signingKeyService.RegisterKeyAsync(request));
    }

    [Fact]
    public async Task RegisterKey_WithSmallKeySize_ShouldThrowBadRequest()
    {
        // Arrange
        var userId = 1;
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(userId);
        
        var smallKey = GenerateTestRsaPublicKey(1024); // Too small

        var request = new CreateSigningKeyRequestDto
        {
            PublicKeyPem = smallKey
        };

        // Act & Assert
        await Assert.ThrowsAsync<BadRequestException>(() => 
            _signingKeyService.RegisterKeyAsync(request));
    }

    [Fact]
    public async Task RegisterSecondKey_ShouldRevokeFirstKey()
    {
        // Arrange
        var userId = 1;
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(userId);
        
        var firstKey = GenerateTestRsaPublicKey(2048);
        var secondKey = GenerateTestRsaPublicKey(2048);

        // Act - Register first key
        var firstResult = await _signingKeyService.RegisterKeyAsync(new CreateSigningKeyRequestDto
        {
            PublicKeyPem = firstKey
        });

        // Register second key
        var secondResult = await _signingKeyService.RegisterKeyAsync(new CreateSigningKeyRequestDto
        {
            PublicKeyPem = secondKey
        });

        // Assert
        var allKeys = await _signingKeyRepository.GetKeysByUserIdAsync(userId);
        var activeKeys = allKeys.Where(k => k.IsActive).ToList();
        var revokedKeys = allKeys.Where(k => k.IsRevoked).ToList();

        Assert.Single(activeKeys);
        Assert.Single(revokedKeys);
        Assert.Equal(secondResult.KeyId, activeKeys[0].KeyId);
        Assert.Equal(firstResult.KeyId, revokedKeys[0].KeyId);
        Assert.NotNull(revokedKeys[0].RevokedAt);
    }

    [Fact]
    public async Task GetCurrentKey_WhenNoKey_ShouldReturnNull()
    {
        // Arrange
        var userId = 1;
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(userId);

        // Act
        var result = await _signingKeyService.GetCurrentKeyAsync();

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task GetCurrentKey_WhenHasKey_ShouldReturnKey()
    {
        // Arrange
        var userId = 1;
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(userId);
        
        var publicKey = GenerateTestRsaPublicKey(2048);
        
        await _signingKeyService.RegisterKeyAsync(new CreateSigningKeyRequestDto
        {
            PublicKeyPem = publicKey
        });

        // Act
        var result = await _signingKeyService.GetCurrentKeyAsync();

        // Assert
        Assert.NotNull(result);
        Assert.Equal(publicKey, result.PublicKeyPem);
    }

    [Fact]
    public async Task UserCannotSeeOtherUsersKeys()
    {
        // Arrange
        var user1Id = 1;
        var user2Id = 2;
        
        // User 1 registers a key
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(user1Id);
        await _signingKeyService.RegisterKeyAsync(new CreateSigningKeyRequestDto
        {
            PublicKeyPem = GenerateTestRsaPublicKey(2048)
        });

        // User 2 tries to get keys
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(user2Id);
        var user2Keys = await _signingKeyRepository.GetKeysByUserIdAsync(user2Id);

        // Assert
        Assert.Empty(user2Keys);
    }

    [Fact]
    public async Task VerifySignature_WithValidSignature_ShouldReturnTrue()
    {
        // Arrange
        var userId = 1;
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(userId);
        
        // Generate RSA key pair for testing
        using var rsa = RSA.Create(2048);
        var publicKeyPem = ExportPublicKeyToPem(rsa);
        
        // Register the public key
        await _signingKeyService.RegisterKeyAsync(new CreateSigningKeyRequestDto
        {
            PublicKeyPem = publicKeyPem
        });

        var testData = Encoding.UTF8.GetBytes("Test data to sign");
        var signature = rsa.SignData(testData, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        // Act
        var isValid = await _signingKeyService.VerifySignatureAsync(testData, signature, userId);

        // Assert
        Assert.True(isValid);
    }

    [Fact]
    public async Task VerifySignature_WithInvalidSignature_ShouldReturnFalse()
    {
        // Arrange
        var userId = 1;
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(userId);
        
        // Generate RSA key pair
        using var rsa = RSA.Create(2048);
        var publicKeyPem = ExportPublicKeyToPem(rsa);
        
        await _signingKeyService.RegisterKeyAsync(new CreateSigningKeyRequestDto
        {
            PublicKeyPem = publicKeyPem
        });

        var testData = Encoding.UTF8.GetBytes("Test data to sign");
        var wrongData = Encoding.UTF8.GetBytes("Wrong data");
        var signature = rsa.SignData(wrongData, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        // Act
        var isValid = await _signingKeyService.VerifySignatureAsync(testData, signature, userId);

        // Assert
        Assert.False(isValid);
    }

    [Fact]
    public async Task VerifySignature_WithoutKey_ShouldReturnFalse()
    {
        // Arrange
        var userId = 1;
        _currentUserServiceMock.Setup(x => x.GetUserId()).Returns(userId);
        
        var testData = Encoding.UTF8.GetBytes("Test data");
        var signature = new byte[256]; // Random signature

        // Act
        var isValid = await _signingKeyService.VerifySignatureAsync(testData, signature, userId);

        // Assert
        Assert.False(isValid);
    }

    private string GenerateTestRsaPublicKey(int keySize)
    {
        using var rsa = RSA.Create(keySize);
        return ExportPublicKeyToPem(rsa);
    }

    private string GenerateTestRsaPrivateKey(int keySize)
    {
        using var rsa = RSA.Create(keySize);
        return ExportPrivateKeyToPem(rsa);
    }

    private string ExportPublicKeyToPem(RSA rsa)
    {
        var publicKey = rsa.ExportSubjectPublicKeyInfo();
        var base64 = Convert.ToBase64String(publicKey);
        
        return $"-----BEGIN PUBLIC KEY-----\n{base64}\n-----END PUBLIC KEY-----";
    }

    private string ExportPrivateKeyToPem(RSA rsa)
    {
        var privateKey = rsa.ExportPkcs8PrivateKey();
        var base64 = Convert.ToBase64String(privateKey);
        
        return $"-----BEGIN PRIVATE KEY-----\n{base64}\n-----END PRIVATE KEY-----";
    }

    public void Dispose()
    {
        _dbContext?.Dispose();
    }
}