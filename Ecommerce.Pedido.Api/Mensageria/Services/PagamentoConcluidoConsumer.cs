using Ecommerce.Pedido.Api.Domain.GlobalErros.Exceptions;
using Ecommerce.Pedido.Api.Infrastructure.Data;
using Ecommerce.Pedido.Api.Mensageria.Configuration;
using Ecommerce.Pedido.Api.Mensageria.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Text;
using System.Text.Json;

namespace Ecommerce.Pedido.Api.Mensageria.Services;

public class PagamentoConcluidoConsumer(
   ILogger<PagamentoConcluidoConsumer> logger,
   IOptions<RabbitMqSettings> rabbitOptions,
   IServiceProvider serviceProvider) : BackgroundService
{
    private const string QueueName = "pagamento-concluido-queue";
    private readonly RabbitMqSettings _settings = rabbitOptions.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _settings.Host,
            Port = _settings.Port,
            UserName = _settings.Username,
            Password = _settings.Password
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await factory.CreateConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

                await RabbitMqTopologyBuilder.DeclareQueueWithDlqAsync(channel, QueueName, stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);

                consumer.ReceivedAsync += async (model, ea) =>
                {
                    try
                    {
                        var body = ea.Body.ToArray();
                        var message = Encoding.UTF8.GetString(body);
                        var evento = JsonSerializer.Deserialize<PagamentoConcluidoEvent>(message);

                        if (evento is null)
                        {
                            logger.LogWarning("⚠️ Mensagem vazia ou inválida recebida na fila {QueueName}. Enviando para DLQ.", QueueName);
                            await TentarNackAsync(channel, ea.DeliveryTag, requeue: false);
                            return;
                        }

                        logger.LogInformation("📩 Resposta de pagamento recebida para o Pedido ID: {PedidoId}", evento.PedidoId);

                        using var scope = serviceProvider.CreateScope();
                        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                        var pedido = await dbContext.Pedidos
                            .FirstOrDefaultAsync(p => p.Id == evento.PedidoId, stoppingToken);

                        if (pedido is null)
                        {
                            logger.LogWarning("⚠️ Pedido ID: {PedidoId} não foi localizado no banco de dados.", evento.PedidoId);
                            await TentarAckAsync(channel, ea.DeliveryTag);
                            return;
                        }

                        if (pedido.Status == StatusPedido.Processando)
                        {
                            pedido.AlterarStatus(evento.Status);
                            await dbContext.SaveChangesAsync(stoppingToken);
                            logger.LogInformation("✅ Pedido ID: {PedidoId} atualizado no banco com sucesso!", evento.PedidoId);
                        }
                        else if (pedido.Status == evento.Status)
                        {
                            logger.LogWarning("⚠️ Pedido ID: {PedidoId} já estava com o status {StatusAtual}. Nenhuma alteração feita.", evento.PedidoId, pedido.Status);
                        }
                        else
                        {
                            logger.LogWarning("⚠️ Pedido ID: {PedidoId} não está no status 'Processando'. Status atual: {StatusAtual}", evento.PedidoId, pedido.Status);
                        }

                        await TentarAckAsync(channel, ea.DeliveryTag);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        logger.LogInformation("🛑 Processamento interrompido por cancelamento do serviço na fila {QueueName}.", QueueName);
                        await TentarNackAsync(channel, ea.DeliveryTag, requeue: true);
                    }
                    catch (JsonException ex)
                    {
                        logger.LogError(ex, "❌ JSON inválido na fila {QueueName}. Descartando/DLQ sem requeue.", QueueName);
                        await TentarNackAsync(channel, ea.DeliveryTag, requeue: false);
                    }
                    catch (DomainException ex)
                    {
                        logger.LogError(ex, "❌ Erro de domínio ao processar pagamento na fila {QueueName}. Sem requeue.", QueueName);
                        await TentarNackAsync(channel, ea.DeliveryTag, requeue: false);
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "❌ Erro transitório ao processar pagamento na fila {QueueName}. Reenfileirando.", QueueName);
                        await TentarNackAsync(channel, ea.DeliveryTag, requeue: true);
                    }
                };

                await channel.BasicConsumeAsync(
                    queue: QueueName,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                logger.LogInformation(" [*] Aguardando mensagens na fila: {Queue}", QueueName);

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
                logger.LogWarning(ex, "⚠️ Falha ao conectar ou consumir a fila {QueueName} no RabbitMQ. Tentando novamente em 5s...", QueueName);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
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
                    logger.LogWarning(ex, "⚠️ Falha ao enviar ACK para DeliveryTag {DeliveryTag} na fila {QueueName}.", deliveryTag, QueueName);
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
                    logger.LogWarning(ex, "⚠️ Falha ao enviar NACK (requeue={Requeue}) para DeliveryTag {DeliveryTag} na fila {QueueName}.", requeue, deliveryTag, QueueName);
                }
            }
        }
    }
}