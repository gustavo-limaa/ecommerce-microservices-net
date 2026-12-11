using Ecommerce.Pedido.Api.Domain.Entity;
using Ecommerce.Pedido.Api.Domain.GlobalErros.Exceptions;
using Ecommerce.Pedido.Api.Domain.Interface;
using Ecommerce.Pedido.Api.Infrastructure.Data;
using Ecommerce.Pedido.Api.Mensageria.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Text;
using System.Text.Json;

namespace Ecommerce.Pedido.Api.Mensageria.Services;

public class ProdutoCriadoConsumer : BackgroundService
{
    private readonly RabbitMqSettings _settings;
    private readonly ILogger<ProdutoCriadoConsumer> _logger;
    private readonly IServiceProvider _serviceProvider;

    public ProdutoCriadoConsumer(
        IOptions<RabbitMqSettings> options,
        ILogger<ProdutoCriadoConsumer> logger,
        IServiceProvider serviceProvider)
    {
        _settings = options.Value;
        _logger = logger;
        _serviceProvider = serviceProvider;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 🎯 1. Liberta o arranque da API (impede que o Kestrel trave se o RabbitMQ demorar)
        await Task.Yield();

        try
        {
            var factory = new ConnectionFactory
            {
                HostName = _settings.Host,
                Port = _settings.Port,
                UserName = _settings.Username,
                Password = _settings.Password
            };

            const string queueName = "produto-criado-queue";

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await using var connection = await factory.CreateConnectionAsync(stoppingToken);
                    await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

                    await RabbitMqTopologyBuilder.DeclareQueueWithDlqAsync(channel, queueName, stoppingToken);

                    var consumer = new AsyncEventingBasicConsumer(channel);

                    consumer.ReceivedAsync += async (model, ea) =>
                    {
                        try
                        {
                            var body = ea.Body.ToArray();
                            var message = Encoding.UTF8.GetString(body);
                            var evento = JsonSerializer.Deserialize<ProdutoCriadoEvent>(message);

                            if (evento is null)
                            {
                                _logger.LogWarning("⚠️ Mensagem vazia ou inválida recebida na fila {QueueName}. Enviando para DLQ.", queueName);
                                await TentarNackAsync(channel, ea.DeliveryTag, requeue: false);
                                return;
                            }

                            _logger.LogInformation("📦 Evento de produto criado recebido na fila {QueueName} para o Produto ID: {ProdutoId}", queueName, evento.Id);

                            using var scope = _serviceProvider.CreateScope();

                            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                            var produtoExistente = await dbContext.ProdutosSincronizados
                                .FirstOrDefaultAsync(p => p.Id
                                == evento.Id, stoppingToken);

                            if (produtoExistente is null)
                            {
                                // Produto não existe, criar novo registro
                                var novoProduto = new ProdutoSincronizado(
                                 id: evento.Id,
                                    nome: evento.Nome,
                                    preco: evento.Preco,
                                    estoque: evento.Estoque,
                                    ativo: true
                                );
                                dbContext.ProdutosSincronizados.Add(novoProduto);
                            }
                            else
                            {
                                // Produto existe, atualizar informações
                                produtoExistente.Nome = evento.Nome;
                                produtoExistente.Preco = evento.Preco;
                                produtoExistente.Estoque = evento.Estoque;
                                produtoExistente.Ativo = true;
                            }

                            await TentarAckAsync(channel, ea.DeliveryTag);
                        }
                        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                        {
                            _logger.LogInformation("🛑 Processamento interrompido por cancelamento do serviço na fila {QueueName}.", queueName);
                            await TentarNackAsync(channel, ea.DeliveryTag, requeue: true);
                        }
                        catch (JsonException ex)
                        {
                            _logger.LogError(ex, "❌ JSON inválido na fila {QueueName}. Sem requeue.", queueName);
                            await TentarNackAsync(channel, ea.DeliveryTag, requeue: false);
                        }
                        catch (DomainException ex)
                        {
                            _logger.LogError(ex, "❌ Erro de domínio ao processar produto criado na fila {QueueName}. Sem requeue.", queueName);
                            await TentarNackAsync(channel, ea.DeliveryTag, requeue: false);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "❌ Erro inesperado ao processar produto criado na fila {QueueName}. Reenfileirando.", queueName);
                            await TentarNackAsync(channel, ea.DeliveryTag, requeue: true);
                        }
                    };

                    await channel.BasicConsumeAsync(
                        queue: queueName,
                        autoAck: false,
                        consumer: consumer,
                        cancellationToken: stoppingToken);

                    while (!stoppingToken.IsCancellationRequested && connection.IsOpen && channel.IsOpen)
                    {
                        await Task.Delay(1000, stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "⚠️ Falha ao conectar ou consumir a fila {QueueName} no RabbitMQ. Tentando novamente em 5s...", queueName);

                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }

            async Task TentarAckAsync(IChannel ch, ulong deliveryTag)
            {
                if (!ch.IsOpen) return;

                try
                {
                    await ch.BasicAckAsync(deliveryTag, multiple: false, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "⚠️ Falha ao enviar ACK para DeliveryTag {DeliveryTag} na fila {QueueName}.", deliveryTag, queueName);
                }
            }

            async Task TentarNackAsync(IChannel ch, ulong deliveryTag, bool requeue)
            {
                if (!ch.IsOpen) return;

                try
                {
                    await ch.BasicNackAsync(deliveryTag, multiple: false, requeue: requeue, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "⚠️ Falha ao enviar NACK (requeue={Requeue}) para DeliveryTag {DeliveryTag} na fila {QueueName}.", requeue, deliveryTag, queueName);
                }
            }
            _logger.LogInformation(" [*] Aguardando mensagens na fila: {Queue}", queueName);

            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Worker ProdutoCriadoConsumer foi encerrado.");
        }
    }
}