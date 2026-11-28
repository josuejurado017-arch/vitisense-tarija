using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitiSense.Api.Data;

namespace VitiSense.Api.Campo;

public class TelegramDraft
{
    public string Nonce { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public Guid Operation { get; set; } = Guid.NewGuid();
    public int? ParcelaId { get; set; }
    public int? OrdenId { get; set; }
    public int? IncidenciaId { get; set; }
    public int? TrabajoId { get; set; }
    public int? LoteId { get; set; }
    public int? ProductoId { get; set; }
    public string Categoria { get; set; } = "Otro";
    public string Descripcion { get; set; } = "";
    public string Prioridad { get; set; } = "Normal";
    public string Resultado { get; set; } = "Pendiente de verificar";
    public List<MaterialInput> Materiales { get; set; } = [];
    public List<string> Fotos { get; set; } = [];
    public double? Latitud { get; set; }
    public double? Longitud { get; set; }
}

public class TelegramUpdateHandler(VitiSenseDbContext db, CampoAccess access, LinkService links,
    TrabajoService trabajos, BitacoraService bitacora, IOptions<TelegramOptions> options, VitiSense.Api.SantaAna.SantaAnaService santaAna)
{
    private static readonly object Menu = new { keyboard = new[] {
        new[] { new { text = "🧑‍🌾 Mi trabajo" }, new { text = "⚠️ Avisar un problema" } },
        new[] { new { text = "📍 Ver mi parcela" }, new { text = "❓ Ayuda" } }
    }, resize_keyboard = true, is_persistent = true };
    private static readonly object Back = new { keyboard = new[] { new[] { new { text = "⬅️ Volver" }, new { text = "❌ Cancelar" } } }, resize_keyboard = true };
    private static long Num(JsonNode? node) => node?.GetValue<long>() ?? 0;
    private static string Str(JsonNode? node) => node?.GetValue<string>() ?? "";

    public void Send(long chat, string text, object? markup = null, TelegramVinculo? link = null, string? key = null)
    {
        db.TelegramSalidas.Add(new TelegramSalida { Clave = key ?? Guid.NewGuid().ToString("N"), ChatId = chat, OperarioId = link?.OperarioId, VinculoId = link?.Id,
            Payload = JsonSerializer.Serialize(new { chat_id = chat, text, reply_markup = markup }) });
    }
    private static object Buttons(TelegramDraft draft, params (string Text, string Action)[] actions) => new {
        inline_keyboard = actions.Select(a => new[] { new { text = a.Text, callback_data = draft.Nonce + "|" + a.Action } }).ToArray()
    };

    public async Task Handle(JsonNode update)
    {
        var updateId = Num(update["update_id"]);
        var callback = update["callback_query"];
        var message = callback?["message"] ?? update["message"];
        var from = callback?["from"] ?? message?["from"];
        var userId = Num(from?["id"]); var chatId = Num(message?["chat"]?["id"]);
        await using var tx = await db.Database.BeginTransactionAsync();
        var key = "telegram-user:" + userId;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key},0))");
        if (await db.TelegramUpdates.AnyAsync(u => u.Id == updateId)) { await tx.CommitAsync(); return; }
        if (message == null || Str(message["chat"]?["type"]) != "private" || userId <= 0 || chatId != userId || from?["is_bot"]?.GetValue<bool>() == true)
        {
            db.TelegramUpdates.Add(new() { Id = updateId }); await db.SaveChangesAsync(); await tx.CommitAsync(); return;
        }
        if (callback != null) db.TelegramSalidas.Add(new TelegramSalida { ChatId = chatId, Metodo = "answerCallbackQuery", Payload = JsonSerializer.Serialize(new { callback_query_id = Str(callback["id"]) }) });
        var session = await db.TelegramConversaciones.FindAsync(userId);
        if (session == null) { session = new() { Id = userId, ChatId = chatId }; db.TelegramConversaciones.Add(session); }
        var draft = JsonSerializer.Deserialize<TelegramDraft>(session.Datos) ?? new();
        var text = Str(message["text"]);
        var binding = await db.TelegramVinculos.FirstOrDefaultAsync(v => v.TelegramUserId == userId && v.TelegramChatId == chatId && v.Activo);
        try
        {
            if (text.StartsWith("/start ", StringComparison.Ordinal))
            {
                var hash = CampoValidation.Hash(text[7..].Trim());
                var invitation = await db.TelegramInvitaciones.FirstOrDefaultAsync(i => i.TokenHash == hash && !i.Revocada && i.UsadaUtc == null && i.VenceUtc > DateTime.UtcNow);
                if (invitation == null)
                {
                    access.Audit(null, "InvitacionRechazada", "Enlace no vigente o ya usado", telegramId: userId);
                    Send(chatId, "Ese enlace ya no sirve. Pide uno nuevo al encargado.");
                }
                else
                {
                    session.InvitacionId = invitation.Id; session.Estado = "Contacto"; draft = new();
                    Send(chatId, "Para activar tu acceso, pulsa Compartir mi contacto. No escribas tu numero.", new {
                        keyboard = new object[][] { [new { text = "📱 Compartir mi contacto", request_contact = true }], [new { text = "❌ Cancelar" }] }, resize_keyboard = true, one_time_keyboard = true
                    });
                }
            }
            else if (session.Estado == "Contacto" && message["contact"] is JsonNode contact)
            {
                var result = message["forward_origin"] != null ? TelegramActivationResult.ForeignContact
                    : await links.Activate(session, userId, Num(contact["user_id"]), Str(contact["phone_number"]));
                if (result == TelegramActivationResult.Activated)
                {
                    binding = db.TelegramVinculos.Local.First(v => v.TelegramUserId == userId && v.Activo);
                    Send(chatId, "✅ Ya puedes trabajar. Elige un boton.", Menu, binding); draft = new();
                }
                else Send(chatId, result switch {
                    TelegramActivationResult.ForeignContact => "No pude comprobar que el contacto sea tuyo. Pulsa el boton 📱 Compartir mi contacto; no reenvies ni adjuntes otro contacto.",
                    TelegramActivationResult.PhoneMismatch => "El celular recibido no coincide con el registrado para esta invitacion o su formato no es valido. El nombre no se utiliza. Pide al encargado revisar el celular del operario de este enlace.",
                    TelegramActivationResult.AccountInactive => "El registro o la cuenta del operario no esta activo. Pide al encargado revisar su acceso.",
                    TelegramActivationResult.AlreadyLinked => "La cuenta de Telegram o el operario ya tiene una vinculacion activa. Pide al encargado revisarla; no se reemplazo ningun vinculo.",
                    _ => "La invitacion ya no esta disponible. Pide un enlace nuevo al encargado."
                });
            }
            else if (binding == null)
            {
                // /start nunca crea operarios, usuarios ni cambia celulares.
                Send(chatId, "Pide tu enlace personal al encargado. Aqui no se registran trabajadores.");
            }
            else
            {
                await access.LockOperario(binding.OperarioId);
                var actor = await access.FromUser(binding.UsuarioId); // Revalidar desactivacion y asignaciones en cada evento.
                if (actor.OperarioId != binding.OperarioId) throw new CampoException("Tu acceso cambio. Habla con el encargado.", 403);
                if (text.Contains("Cancelar") || text.Contains("Volver") || text is "/start" or "/menu")
                { draft = new(); session.Estado = "Menu"; Send(chatId, "Elige lo que necesitas.", Menu, binding); }
                else if (text.Contains("Mi trabajo")) await ShowWork(actor, session, draft = new(), binding);
                else if (text.Contains("Avisar un problema"))
                {
                    draft = new(); var parcels = await db.Parcelas.IgnoreQueryFilters().Where(p => actor.Parcelas.Contains(p.Id)).OrderBy(p => p.Nombre).ToListAsync();
                    if (parcels.Count == 1) { draft.ParcelaId = parcels[0].Id; await AskCategory(session, draft, binding); }
                    else { session.Estado = "Parcela"; Send(chatId, "¿En que parcela esta el problema?", Buttons(draft, parcels.Select(p => (p.Nombre, "parcela:" + p.Id)).ToArray()), binding); }
                }
                else if (text.Contains("Ver mi parcela")) await ShowParcels(actor, session, draft = new(), binding);
                else if (text.Contains("Ayuda")) { session.Estado = "Menu"; Send(chatId, "🧑‍🌾 Mi trabajo: ver y terminar tareas.\n⚠️ Avisar un problema: contar lo que paso y enviar una foto.\n📍 Ver mi parcela: consultar tu lugar de trabajo.\nSi te equivocas, pulsa Cancelar. En una emergencia, llama al encargado.", Menu, binding); }
                else if (callback != null)
                {
                    var data = Str(callback["data"]);
                    if (data.StartsWith("ack:") && Guid.TryParse(data[4..], out var noticeId))
                    {
                        var notice = await db.TelegramSalidas.FirstOrDefaultAsync(n => n.Id == noticeId && n.OperarioId == actor.OperarioId && n.VinculoId == binding.Id && n.EnviadaUtc != null);
                        if (notice == null) throw new CampoException("Ese aviso no esta disponible.");
                        notice.RecibidaUtc ??= DateTime.UtcNow; access.Audit(actor, "AvisoRecibido", noticeId.ToString());
                        Send(chatId, "✅ Anote que recibiste el aviso. El trabajo y el problema siguen abiertos.", Menu, binding);
                    }
                    else
                    {
                        var parts = data.Split('|', 2);
                        if (parts.Length != 2 || parts[0] != draft.Nonce) throw new CampoException("Ese boton es anterior. Pulsa Mi trabajo para ver la informacion actual.");
                        await Action(actor, session, draft, binding, parts[1]);
                    }
                }
                else await Message(actor, session, draft, binding, message);
            }
        }
        catch (CampoException ex) { Send(chatId, ex.Message + "\nPuedes reintentar o pulsar Cancelar.", binding == null ? null : Back, binding); }
        session.ActualizadaUtc = DateTime.UtcNow; session.Datos = JsonSerializer.Serialize(draft);
        db.TelegramUpdates.Add(new() { Id = updateId });
        await db.SaveChangesAsync(); await tx.CommitAsync();
        // Respuestas en outbox: solo se envian despues del commit. Nunca "guardado" antes de guardar.
    }

    private async Task<VitiSense.Api.Models.OrdenTrabajo> Order(CampoActor actor, int id)
    {
        var order = await db.OrdenesTrabajo.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == id && o.OperarioAsignadoId == actor.OperarioId) ?? throw new CampoException("No encuentro ese trabajo entre tus tareas.", 403);
        actor.Demand(order.ParcelaId); return order;
    }
    private async Task ShowWork(CampoActor actor, TelegramConversacion s, TelegramDraft d, TelegramVinculo b)
    {
        s.Estado = "Trabajos";
        var orders = await db.OrdenesTrabajo.IgnoreQueryFilters().Where(o => o.OperarioAsignadoId == actor.OperarioId && actor.Parcelas.Contains(o.ParcelaId) && o.Estado != "Completada").OrderBy(o => o.FechaCreacionUtc).Take(25).ToListAsync();
        var buttons = orders.Select(o => (o.TipoLabor + (o.Estado == "EnProgreso" ? " ▶️" : ""), "orden:" + o.Id)).ToList();
        buttons.Add(("⚠️ Ver problemas", "problemas"));
        Send(b.TelegramChatId, orders.Count == 0 ? "No tienes tareas pendientes. Puedes ver los problemas de tu parcela." : "Elige el trabajo que vas a realizar.", Buttons(d, buttons.ToArray()), b);
    }
    private async Task AskCategory(TelegramConversacion s, TelegramDraft d, TelegramVinculo b)
    {
        var p = await db.Parcelas.IgnoreQueryFilters().FirstAsync(p => p.Id == d.ParcelaId);
        s.Estado = "Categoria"; Send(b.TelegramChatId, $"📍 {p.Nombre}\n¿Que problema encontraste?", Buttons(d, ("💧 Fuga", "cat:Fuga"), ("🚿 Riego", "cat:Riego"), ("🌱 Cultivo", "cat:Cultivo"), ("🟤 Suelo", "cat:Suelo"), ("Otro", "cat:Otro")), b);
    }
    private async Task ShowParcels(CampoActor actor, TelegramConversacion s, TelegramDraft d, TelegramVinculo b)
    {
        var parcels = await db.Parcelas.IgnoreQueryFilters().Where(p => actor.Parcelas.Contains(p.Id)).ToListAsync();
        s.Estado = "Menu";
        Send(b.TelegramChatId, string.Join("\n\n", parcels.Select(p => $"📍 {p.Nombre}\n{p.VariedadUva} · {p.Hectareas} ha\n" + (p.GeografiaVerificadaUtc == null ? "Ubicacion pendiente" : "Limites revisados por el encargado"))), Buttons(d, ("💧 Agua y drenaje", "agua"), ("🍇 Calidad de mi uva", "calidad")), b);
        if (options.Value.PublicUrlValid) Send(b.TelegramChatId, "Puedes consultar el mapa. Ingresa con tu cuenta personal.", new { inline_keyboard = new[] { new[] { new { text = "🗺️ Abrir mi parcela", url = options.Value.PublicWebUrl.TrimEnd('/') + "/campo" } } } }, b);
        else Send(b.TelegramChatId, "El encargado aun debe configurar la direccion del mapa para celulares.", Menu, b);
    }
    private async Task Materials(TelegramConversacion s, TelegramDraft d, TelegramVinculo b, int page = 0)
    {
        s.Estado = "Producto";
        var products = await db.Insumos.OrderBy(i => i.Nombre).Skip(Math.Max(page, 0) * 15).Take(16).ToListAsync();
        var buttons = products.Take(15).Select(p => ($"{p.Nombre} ({p.Unidad})", "producto:" + p.Id)).ToList();
        if (page > 0) buttons.Add(("⬅️ Anteriores", "productos:" + (page - 1)));
        if (products.Count > 15) buttons.Add(("➡️ Mas materiales", "productos:" + (page + 1)));
        buttons.Add(("✅ Continuar", "resumenTrabajo"));
        Send(b.TelegramChatId, "Elige el material por su nombre.", Buttons(d, buttons.ToArray()), b);
    }
    private async Task WorkSummary(TelegramConversacion s, TelegramDraft d, TelegramVinculo b)
    {
        var order = await db.OrdenesTrabajo.IgnoreQueryFilters().FirstAsync(o => o.Id == d.OrdenId);
        var parcel = await db.Parcelas.IgnoreQueryFilters().FirstAsync(p => p.Id == order.ParcelaId);
        var ids = d.Materiales.Select(m => m.InsumoId).ToArray();
        var products = await db.Insumos.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Nombre);
        var materials = d.Materiales.Count == 0 ? "No utilice materiales" : string.Join("\n", d.Materiales.Select(m => $"• {products[m.InsumoId]}: {m.Cantidad} {m.Unidad}"));
        s.Estado = "ConfirmarTrabajo";
        Send(b.TelegramChatId, $"📍 {parcel.Nombre}\n{order.TipoLabor}\nLo que hiciste: {d.Descripcion}\nResultado: {d.Resultado}\n{materials}\n\n¿Confirmas? Al guardar se descuentan los materiales.", Buttons(d, ("✅ Confirmar y guardar", "guardarTrabajo"), ("❌ Cancelar", "cancelar")), b);
    }
    private async Task Action(CampoActor actor, TelegramConversacion s, TelegramDraft d, TelegramVinculo b, string action)
    {
        var a = action.Split(':', 2); var id = a.Length == 2 && int.TryParse(a[1], out var parsed) ? parsed : 0;
        if (a[0] == "cancelar") { s.Estado = "Menu"; s.Datos = "{}"; d.Nonce = Guid.NewGuid().ToString("N")[..8]; Send(b.TelegramChatId, "Cancelado. No guarde cambios.", Menu, b); return; }
        if (a[0] == "agua") {
            var water = await santaAna.Agua(actor,1);
            var text = string.Join("\n", water.Take(15).Select(p => $"{p.Parcela} · {p.Nombre}: {(p.Valor.HasValue ? p.Valor + " " + p.Unidad : "Sin datos")} · {p.Estado} · {p.Origen} · {p.FechaUtc:yyyy-MM-dd HH:mm} UTC"));
            Send(b.TelegramChatId, text.Length == 0 ? "Sin datos de agua en tus parcelas de Santa Ana." : text, Menu,b); return;
        }
        if (a[0] == "calidad") {
            var ids = await db.Lotes.IgnoreQueryFilters().Where(l => l.Finca != null && l.Finca.Codigo == VitiSense.Api.SantaAna.SantaAnaService.Codigo && actor.Parcelas.Contains(l.ParcelaId)).Select(l => l.Id).ToArrayAsync();
            var ds = await db.DestinosCosecha.Where(x => ids.Contains(x.LoteId)).OrderBy(x => x.Id).Take(15).ToListAsync();
            var text = new List<string>();
            foreach(var dest in ds) { var e = await db.EvaluacionesCalidad.Where(e => e.DestinoId == dest.Id).OrderByDescending(e => e.FechaUtc).FirstOrDefaultAsync(); text.Add($"{dest.Codigo} · {dest.Destino}: {e?.Resultado ?? "Pendiente, sin evaluacion"}"); }
            Send(b.TelegramChatId, (text.Count == 0 ? "Sin controles de calidad para tus parcelas." : string.Join("\n",text)) + "\nControl interno; no es certificacion oficial.",Menu,b); return;
        }
        if (a[0] == "orden")
        {
            var o = await Order(actor, id); d.OrdenId = o.Id; d.ParcelaId = o.ParcelaId;
            var p = await db.Parcelas.IgnoreQueryFilters().FirstAsync(p => p.Id == o.ParcelaId);
            Send(b.TelegramChatId, $"📍 {p.Nombre}\n{o.TipoLabor}\n{o.DescripcionTarea}", o.Estado == "EnProgreso" ? Buttons(d, ("✅ Termine", "fin:" + id)) : Buttons(d, ("▶️ Empezar", "inicio:" + id)), b); s.Estado = "Orden";
        }
        else if (a[0] == "inicio" && s.Estado == "Orden") { await Order(actor, id); await trabajos.Start(actor, id); Send(b.TelegramChatId, "▶️ Trabajo empezado. Cuando termines, pulsa Termine.", Buttons(d, ("✅ Termine", "fin:" + id)), b); }
        else if (a[0] == "fin" && s.Estado == "Orden")
        {
            var o = await Order(actor, id); if (o.Estado != "EnProgreso") throw new CampoException("Primero pulsa Empezar.");
            d.OrdenId = id; d.Materiales.Clear(); d.Operation = Guid.NewGuid(); s.Estado = "DescripcionTrabajo";
            Send(b.TelegramChatId, "¿Que hiciste? Escribe una frase corta.", Back, b);
        }
        else if (a[0] == "resultado" && s.Estado == "ResultadoTrabajo")
        { d.Resultado = a[1] == "si" ? "Operario informa resuelto; pendiente de verificar" : "Operario informa que sigue el problema; pendiente de verificar"; s.Estado = "Materiales"; Send(b.TelegramChatId, "¿Usaste materiales?", Buttons(d, ("🧰 Si, use materiales", "materiales:si"), ("No utilice materiales", "materiales:no")), b); }
        else if (a[0] == "materiales" && s.Estado == "Materiales") { if (a[1] == "no") { d.Materiales.Clear(); await WorkSummary(s, d, b); } else await Materials(s, d, b); }
        else if (a[0] == "productos" && s.Estado is "Producto" or "MasMateriales") await Materials(s, d, b, id);
        else if (a[0] == "producto" && s.Estado == "Producto")
        { var p = await db.Insumos.FirstOrDefaultAsync(p => p.Id == id) ?? throw new CampoException("Material no encontrado."); d.ProductoId = id; s.Estado = "Cantidad"; Send(b.TelegramChatId, $"¿Cuanto usaste de {p.Nombre}?\nEscribe solo la cantidad en {p.Unidad}. Puedes usar 2 o 2,5, sin separador de miles.", Back, b); }
        else if (a[0] == "resumenTrabajo" && s.Estado is "Producto" or "MasMateriales") await WorkSummary(s, d, b);
        else if (a[0] == "guardarTrabajo" && s.Estado == "ConfirmarTrabajo")
        {
            var o = await Order(actor, d.OrdenId ?? 0);
            var work = await trabajos.Complete(actor, new TrabajoCommand { Idempotencia = d.Operation, OrdenId = o.Id, Actividad = o.TipoLabor, Observaciones = d.Descripcion, Resultado = d.Resultado, Materiales = d.Materiales, Horas = Math.Clamp((DateTime.UtcNow - (o.FechaInicioUtc ?? DateTime.UtcNow.AddHours(-1))).TotalHours, 0.01, 744) });
            d.TrabajoId = work.Id; s.Estado = "TrabajoGuardado"; d.Nonce = Guid.NewGuid().ToString("N")[..8];
            Send(b.TelegramChatId, "✅ Guardado correctamente. El encargado revisara el resultado.", Buttons(d, ("📷 Añadir foto del trabajo", "fotoTrabajo")), b);
        }
        else if (a[0] == "fotoTrabajo" && s.Estado == "TrabajoGuardado") { s.Estado = "FotoTrabajo"; Send(b.TelegramChatId, "Envia una foto del trabajo realizado (maximo 5 MB).", Back, b); }
        else if (a[0] == "parcela" && s.Estado == "Parcela") { actor.Demand(id); d.ParcelaId = id; await AskCategory(s, d, b); }
        else if (a[0] == "cat" && s.Estado == "Categoria") { d.Categoria = a[1]; s.Estado = "DescripcionProblema"; Send(b.TelegramChatId, "¿Que paso? Escribe una frase corta.", Back, b); }
        else if (a[0] == "prioridad" && s.Estado == "Prioridad")
        {
            d.Prioridad = a[1]; s.Estado = "Lote";
            var lots = await db.Lotes.IgnoreQueryFilters().Where(l => l.ParcelaId == d.ParcelaId).Take(20).ToListAsync();
            if (lots.Count == 0) { s.Estado = "FotoProblema"; Send(b.TelegramChatId, "Envia una foto del problema o pulsa Sin foto.", Buttons(d, ("Sin foto", "sinFoto")), b); }
            else Send(b.TelegramChatId, "¿Esta relacionado con un lote de cosecha?", Buttons(d, lots.Select(l => (l.CodigoLote, "lote:" + l.Id)).Append(("Sin lote de cosecha", "lote:0")).ToArray()), b);
        }
        else if (a[0] == "lote" && s.Estado == "Lote") { d.LoteId = id == 0 ? null : id; await bitacora.ValidateLot(d.ParcelaId ?? 0, d.LoteId); s.Estado = "FotoProblema"; Send(b.TelegramChatId, "Envia una foto del problema o pulsa Sin foto.", Buttons(d, ("Sin foto", "sinFoto")), b); }
        else if (a[0] == "sinFoto" && s.Estado == "FotoProblema" || a[0] == "seguirFoto" && s.Estado == "MasFotos")
        { s.Estado = "Ubicacion"; Send(b.TelegramChatId, "¿Quieres compartir donde esta el problema?", new { keyboard = new object[][] { [new { text = "📍 Compartir ubicacion", request_location = true }], [new { text = "Sin ubicacion" }], [new { text = "❌ Cancelar" }] }, resize_keyboard = true }, b); }
        else if (a[0] == "otraFoto" && s.Estado == "MasFotos") { s.Estado = "FotoProblema"; Send(b.TelegramChatId, "Envia otra foto.", Back, b); }
        else if (a[0] == "guardarProblema" && s.Estado == "ConfirmarProblema")
        {
            var incident = await bitacora.Report(actor, new IncidenciaCommand { Idempotencia = d.Operation, ParcelaId = d.ParcelaId ?? 0, LoteCosechaId = d.LoteId, Categoria = d.Categoria, Descripcion = d.Descripcion, Prioridad = d.Prioridad, Latitud = d.Latitud, Longitud = d.Longitud });
            foreach (var file in d.Fotos) db.AdjuntosCampo.Add(new() { IncidenciaId = incident.Id, ParcelaId = incident.ParcelaId, UsuarioId = actor.UsuarioId, TelegramFileId = file, Nombre = "Foto del problema" });
            d.IncidenciaId = incident.Id; s.Estado = "ProblemaGuardado"; d.Nonce = Guid.NewGuid().ToString("N")[..8];
            Send(b.TelegramChatId, $"✅ Guardado correctamente. Aviso {incident.Codigo}. Las fotos quedan asociadas al aviso y se procesaran.", Buttons(d, ("💡 Proponer solucion", "proponer:" + incident.Id)), b);
        }
        else if (a[0] == "problemas")
        {
            var incidents = await db.IncidenciasCampo.Where(i => actor.Parcelas.Contains(i.ParcelaId)).OrderByDescending(i => i.FechaRegistroUtc).Take(20).ToListAsync();
            s.Estado = "Problemas"; Send(b.TelegramChatId, "Elige el aviso para proponer una solucion.", Buttons(d, incidents.Select(i => ($"{i.Codigo}: {i.Categoria} · {i.Estado}", "proponer:" + i.Id)).ToArray()), b);
        }
        else if (a[0] == "proponer") { await bitacora.Incident(actor, id); d.IncidenciaId = id; s.Estado = "Propuesta"; Send(b.TelegramChatId, "¿Que propones hacer? El encargado debe revisarlo antes de autorizar el trabajo.", Back, b); }
        else if (a[0] == "guardarPropuesta" && s.Estado == "ConfirmarPropuesta") { await bitacora.Propose(actor, d.IncidenciaId ?? 0, d.Descripcion); s.Estado = "Menu"; d.Nonce = Guid.NewGuid().ToString("N")[..8]; Send(b.TelegramChatId, "✅ Propuesta guardada. Aun no es una autorizacion ni un trabajo realizado.", Menu, b); }
        else throw new CampoException("Ese boton no corresponde al paso actual. Pulsa Volver.");
    }
    private async Task Message(CampoActor actor, TelegramConversacion s, TelegramDraft d, TelegramVinculo b, JsonNode message)
    {
        var text = Str(message["text"]);
        if (s.Estado == "Cantidad")
        {
            var qty = CampoValidation.Quantity(text); if (d.Materiales.Count >= 30) throw new CampoException("Ya registraste 30 materiales.");
            var product = await db.Insumos.FirstAsync(p => p.Id == d.ProductoId);
            d.Materiales.Add(new(product.Id, qty.ToString(CultureInfo.InvariantCulture), product.Unidad)); s.Estado = "MasMateriales";
            Send(b.TelegramChatId, "¿Usaste otro material?", Buttons(d, ("Añadir otro material", "productos:0"), ("✅ Continuar", "resumenTrabajo")), b);
        }
        else if (s.Estado == "DescripcionTrabajo")
        { CampoValidation.Text(text); d.Descripcion = text; s.Estado = "ResultadoTrabajo"; Send(b.TelegramChatId, "¿Quedo resuelto? El encargado lo verificara despues.", Buttons(d, ("Si", "resultado:si"), ("Sigue el problema", "resultado:no")), b); }
        else if (s.Estado == "DescripcionProblema")
        { CampoValidation.Text(text); d.Descripcion = text; s.Estado = "Prioridad"; Send(b.TelegramChatId, "¿Necesita atencion urgente?", Buttons(d, ("Atencion normal", "prioridad:Normal"), ("⚠️ Urgente", "prioridad:Urgente")), b); }
        else if (s.Estado is "FotoProblema" or "FotoTrabajo" && message["photo"] is JsonArray photos && photos.Count > 0)
        {
            var photo = photos.Last()!; if (Num(photo["file_size"]) > 5_242_880) throw new CampoException("La foto supera 5 MB. Envia una mas pequeña.");
            var fileId = Str(photo["file_id"]);
            if (s.Estado == "FotoTrabajo")
            {
                var work = await db.TrabajosCampo.FindAsync(d.TrabajoId ?? 0) ?? throw new CampoException("Trabajo no encontrado.");
                actor.Demand(work.ParcelaId); if (work.OperarioId != actor.OperarioId) throw new CampoException("Trabajo no autorizado.", 403);
                db.AdjuntosCampo.Add(new() { TrabajoId = work.Id, ParcelaId = work.ParcelaId, UsuarioId = actor.UsuarioId, TelegramFileId = fileId, Nombre = "Foto del trabajo" });
                s.Estado = "Menu"; Send(b.TelegramChatId, "✅ Foto asociada al trabajo. Se procesara para que el encargado pueda verla.", Menu, b);
            }
            else
            {
                if (d.Fotos.Count >= 5) throw new CampoException("Puedes adjuntar hasta cinco fotos.");
                d.Fotos.Add(fileId); s.Estado = "MasFotos"; Send(b.TelegramChatId, "Foto añadida al borrador. ¿Quieres añadir otra?", Buttons(d, ("📷 Otra foto", "otraFoto"), ("Continuar", "seguirFoto")), b);
            }
        }
        else if (s.Estado == "Ubicacion" && (text == "Sin ubicacion" || message["location"] != null))
        {
            if (message["location"] is JsonNode location) { d.Latitud = location["latitude"]!.GetValue<double>(); d.Longitud = location["longitude"]!.GetValue<double>(); }
            var p = await db.Parcelas.IgnoreQueryFilters().FirstAsync(p => p.Id == d.ParcelaId); s.Estado = "ConfirmarProblema";
            Send(b.TelegramChatId, $"📍 {p.Nombre}\n{d.Categoria}: {d.Descripcion}\nPrioridad: {d.Prioridad}\nFotos: {d.Fotos.Count}\n¿Confirmas el aviso?", Buttons(d, ("✅ Confirmar y guardar", "guardarProblema"), ("❌ Cancelar", "cancelar")), b);
        }
        else if (s.Estado == "Propuesta")
        { CampoValidation.Text(text); d.Descripcion = text; s.Estado = "ConfirmarPropuesta"; Send(b.TelegramChatId, "Propuesta: " + text + "\n¿La enviamos al encargado para que la revise?", Buttons(d, ("✅ Enviar propuesta", "guardarPropuesta"), ("❌ Cancelar", "cancelar")), b); }
        else Send(b.TelegramChatId, "Usa el boton del paso actual. Puedes pulsar Volver o Cancelar.", Back, b);
    }
}
