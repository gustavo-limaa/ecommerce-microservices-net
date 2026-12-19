using Ecommerce.Catalogo.Api.Application.DTOs;
using Ecommerce.Catalogo.Api.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace Ecommerce.Catalogo.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ProdutosController : ControllerBase
{
    private readonly ICatalogoService _catalogoService;
    private readonly IMemoryCache _memoryCache;

    public ProdutosController(ICatalogoService catalogoService, IMemoryCache memoryCache)
    {
        _catalogoService = catalogoService;
        _memoryCache = memoryCache;
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> ObterPorId(Guid id)
    {
        var produto = await _catalogoService.ObterProdutoPorIdAsync(id);
        return Ok(produto);
    }

    [Authorize(Policy = "AdminOnly")]
    [HttpPost]
    public async Task<IActionResult> Criar([FromBody] CriarProdutoDTO dto)
    {
        var produto = await _catalogoService.CriarProdutoAsync(dto);
        return CreatedAtAction(nameof(ObterPorId), new { id = produto.Id }, produto);
    }

    [Authorize(Policy = "AdminOnly")]
    [HttpPatch("{id:guid}/estoque")]
    public async Task<IActionResult> AtualizarEstoque(Guid id, [FromBody] AtualizarEstoqueDTO dto)
    {
        await _catalogoService.AtualizarEstoqueAsync(id, dto.Quantidade);

        return NoContent();
    }

    [HttpGet]
    public async Task<IActionResult> ObterTodos([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10)
    {
        var cacheKey = $"produtos:p{pageNumber}:s{pageSize}";

        var produtos = await _memoryCache.GetOrCreateAsync(cacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
            return await _catalogoService.ObterPaginacaoAsync(pageNumber, pageSize);
        });
        return Ok(produtos);
    }
}