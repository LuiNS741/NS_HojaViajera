let user = null; let currentOF = ''; let modalUsuarioObj = null; let modalEvidenciaObj = null;
let plantillasRutaRaw = []; let tareasFiltradas = []; let deptosCatalogo = []; let listaUsrGlobal = [];

function formatDate(date) { return !date ? '--' : new Date(date).toLocaleString('es-MX', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }).replace(' a las', ''); }

window.onload = () => {
    modalUsuarioObj = new bootstrap.Modal(document.getElementById('modalUsuario'));
    modalEvidenciaObj = new bootstrap.Modal(document.getElementById('modalEvidencia'));
    const session = localStorage.getItem('erp_session');
    if (session) { user = JSON.parse(session); mostrarApp(); }
}

async function iniciarSesion(e) {
    e.preventDefault();
    const p = { Correo: document.getElementById('txtCorreo').value.trim(), Password: document.getElementById('txtPass').value.trim() };
    try {
        const res = await fetch('/api/usuarios/login', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(p) });
        if (res.ok) { user = await res.json(); localStorage.setItem('erp_session', JSON.stringify(user)); mostrarApp(); }
        else document.getElementById('msgError').style.display = 'block';
    } catch (error) { alert("Error de servidor."); }
}

function cerrarSesion() { localStorage.clear(); location.reload(); }

function mostrarApp() {
    document.getElementById('pantallaLogin').classList.remove('activa'); document.getElementById('pantallaApp').classList.add('activa');
    document.getElementById('lblUsuarioNombre').innerText = user.nombre; document.getElementById('lblUsuarioDepto').innerText = user.departamento;

    if (user.departamento === 'TI' || user.rol === 'TI' || user.puedeConfigurarAlertas || user.puedeVerMetricas) document.getElementById('menuTI').style.display = 'block';
    if (user.puedeAltaOF || user.departamento === 'TI' || user.rol === 'TI') document.getElementById('btnMenuNuevaOF').style.display = 'flex';

    cargarCatalogosGlobales(); cargarDashboardGerencial(); cargarOrdenesHojaViajera();
}

function cambiarVista(idVista) {
    document.querySelectorAll('.vista-modulo').forEach(v => v.style.display = 'none');
    document.querySelectorAll('.btn-menu').forEach(b => b.classList.remove('active'));
    event.currentTarget.classList.add('active'); document.getElementById(idVista).style.display = 'block';
    if (idVista === 'vistaGerencial') cargarDashboardGerencial(); else if (idVista === 'vistaHojaViajera') cargarOrdenesHojaViajera();
    else if (idVista === 'vistaUsuarios') cargarListaUsuarios(); else if (idVista === 'vistaDepartamentos') cargarAdminDepartamentos();
}

async function cargarCatalogosGlobales() {
    try {
        const [clientes, proyectos, deptos, usuarios] = await Promise.all([
            fetch('/api/catalogos/clientes').then(r => r.ok ? r.json() : []),
            fetch('/api/catalogos/proyectos').then(r => r.ok ? r.json() : []),
            fetch('/api/catalogos/departamentos').then(r => r.ok ? r.json() : []),
            fetch('/api/usuarios').then(r => r.ok ? r.json() : [])
        ]);
        if (clientes.length) document.getElementById('selCliente').innerHTML = clientes.map(c => `<option value="${c.nombre}">${c.nombre}</option>`).join('');
        if (proyectos.length) document.getElementById('selProyecto').innerHTML = proyectos.map(p => `<option value="${p.nombre}">${p.nombre}</option>`).join('');
        if (deptos.length) { deptosCatalogo = deptos; document.getElementById('u_depto').innerHTML = deptos.map(d => `<option value="${d.nombre}">${d.nombre}</option>`).join(''); }
        listaUsrGlobal = usuarios;
    } catch (e) { }
}

async function cargarDashboardGerencial() {
    try {
        const data = await (await fetch('/api/ordenesfabricacion/seguimiento-pedidos')).json();
        document.getElementById('kpiEnTiempo').innerText = data.metricas.enTiempo; document.getElementById('kpiAtrasados').innerText = data.metricas.atrasados; document.getElementById('kpiCerrados').innerText = data.metricas.cerrados;
        if (data.ordenes.length === 0) { document.getElementById('tabla-dashboard').innerHTML = '<tr><td colspan="6" class="text-muted py-5 text-center">Sin actividad</td></tr>'; return; }
        document.getElementById('tabla-dashboard').innerHTML = data.ordenes.map((o, i) => {
            let b = o.estatus === 'Atrasado' ? 'badge-danger' : (o.estatus === 'Cerrado' ? 'badge-secondary' : 'badge-success');
            let icon = o.estatus === 'Atrasado' ? '<i class="bi bi-exclamation-circle-fill me-1"></i>' : '';
            return `<tr class="${o.estadoGlobalBruto === 'Cerrado' ? 'opacity-50' : ''}"><td class="text-muted small">${i + 1}</td><td class="text-start"><div class="fw-bold text-primary">${o.id}</div><div class="small text-muted text-truncate" style="max-width: 250px;"><i class="bi bi-building me-1"></i>${o.cliente}</div></td><td class="small fw-semibold">${new Date(o.fechaInicio).toLocaleDateString()}</td><td class="small fw-semibold text-dark">${new Date(o.fechaCompromiso).toLocaleDateString()}</td><td><span class="badge-ns ${b}">${icon}${o.estatus}</span></td><td><span class="badge-ns badge-info">${o.departamentoActivo}</span></td></tr>`;
        }).join('');
    } catch (e) { }
}

// --- WIZARD DE 3 PASOS ---
function resetWizard() { document.getElementById('wizard-paso1').classList.remove('d-none'); document.getElementById('wizard-paso2').classList.add('d-none'); document.getElementById('wizard-paso3').classList.add('d-none'); document.getElementById('txtId').value = ''; }
function volver(paso) { document.getElementById('wizard-paso1').classList.add('d-none'); document.getElementById('wizard-paso2').classList.add('d-none'); document.getElementById('wizard-paso3').classList.add('d-none'); document.getElementById(`wizard-paso${paso}`).classList.remove('d-none'); }

async function consultarIA() {
    const cliente = document.getElementById('selCliente').value; const caja = document.getElementById('cajaIA'); const txt = document.getElementById('txtIA'); const selProceso = document.getElementById('selProceso');
    if (!cliente) return; caja.classList.remove('d-none'); txt.innerHTML = `Analizando historial...`;
    try {
        const data = await (await fetch(`/api/ordenesfabricacion/sugerencias-ia?cliente=${encodeURIComponent(cliente)}`)).json();
        txt.innerHTML = `<span class="text-info fw-bold">${data.mensaje}</span>`;
        if (data.rutaSugerida) { selProceso.value = data.rutaSugerida; selProceso.classList.add('bg-info', 'bg-opacity-10'); }
    } catch (e) { caja.classList.add('d-none'); }
}

async function irSeleccionTareas() {
    if (!document.getElementById('txtId').value) { alert("Escribe un Folio Oficial."); return; }
    const ruta = document.getElementById('selProceso').value;
    const res = await fetch(`/api/ordenesfabricacion/plantillas/${encodeURIComponent(ruta)}`);
    plantillasRutaRaw = await res.json();

    // Muestra todas las tareas para que el usuario las prenda o apague
    document.getElementById('lista-check-tareas').innerHTML = plantillasRutaRaw.map(t => `
        <div class="form-check form-switch border-bottom p-3 m-0 d-flex align-items-center">
            <input class="form-check-input ms-0 me-3" type="checkbox" id="chk_tarea_${t.id}" checked style="width: 2.5em; height: 1.25em;">
            <label class="form-check-label fw-semibold text-dark small" for="chk_tarea_${t.id}">${t.nombreTarea} <br><span class="text-muted" style="font-size:0.7rem;">Depto: ${t.departamentoDefault}</span></label>
        </div>
    `).join('');
    document.getElementById('wizard-paso1').classList.add('d-none'); document.getElementById('wizard-paso2').classList.remove('d-none');
}

function irAsignacionUsuarios() {
    // Solo tomamos las tareas que el usuario dejó encendidas
    tareasFiltradas = plantillasRutaRaw.filter(p => document.getElementById(`chk_tarea_${p.id}`).checked);

    // Recalcula la dependencia para no romper la cascada
    tareasFiltradas.forEach(t => {
        let actualDep = t.dependeDe_ID;
        while (actualDep && !tareasFiltradas.find(x => x.id === actualDep)) {
            let tareaSaltada = plantillasRutaRaw.find(x => x.id === actualDep);
            actualDep = tareaSaltada ? tareaSaltada.dependeDe_ID : null;
        }
        t.dependeReal = actualDep;
    });

    let comboUsuarios = listaUsrGlobal.map(u => `<option value="${u.correo}">${u.nombre} (${u.departamento})</option>`).join('');

    document.getElementById('tabla-asignacion-tareas').innerHTML = tareasFiltradas.map(t => `
        <tr>
            <td class="ps-3 py-3"><div class="fw-bold small text-dark lh-sm">${t.nombreTarea}</div></td>
            <td class="py-3">
                <select class="form-select form-select-sm border-0 bg-light fw-bold text-primary" id="asignar_usr_${t.id}">
                    <option value="">-- Asignar a todo el Depto. (${t.departamentoDefault}) --</option>
                    ${comboUsuarios}
                </select>
            </td>
        </tr>
    `).join('');
    document.getElementById('wizard-paso2').classList.add('d-none'); document.getElementById('wizard-paso3').classList.remove('d-none');
}

async function guardarOrdenDefinitiva() {
    let payloadTareas = tareasFiltradas.map(t => {
        return {
            plantillaId: t.id, nombreTarea: t.nombreTarea,
            departamento: t.departamentoDefault,
            usuarioAsignado: document.getElementById(`asignar_usr_${t.id}`).value,
            duracionHoras: t.duracionHoras, dependeDe_ID: t.dependeReal
        }
    });

    const p = { id: document.getElementById('txtId').value, cliente: document.getElementById('selCliente').value, proyecto: document.getElementById('selProyecto').value, tipoProceso: document.getElementById('selProceso').value, departamentoOrigen: user.departamento, tareas: payloadTareas };

    await fetch('/api/ordenesfabricacion', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(p) });
    bootstrap.Offcanvas.getInstance(document.getElementById('panelNueva')).hide();
    cargarDashboardGerencial(); cargarOrdenesHojaViajera(); resetWizard();
}

// --- HOJA VIAJERA (CANDADOS INVIOLABLES Y TIMELINE) ---
async function cargarOrdenesHojaViajera() {
    try {
        const esAdmin = (user.departamento === 'TI' || user.puedeCancelarOF);
        const data = await (await fetch(`/api/ordenesfabricacion/mis-pendientes?correo=${encodeURIComponent(user.correo)}&depto=${encodeURIComponent(user.departamento)}&esAdmin=${esAdmin}`)).json();

        if (data.length === 0) { document.getElementById('lista-ordenes').innerHTML = '<div class="text-center py-5 text-muted"><i class="bi bi-inbox-fill fs-1 d-block mb-2"></i>Bandeja vacía</div>'; document.getElementById('tabla-tareas').innerHTML = '<tr><td colspan="5" class="py-5 text-muted">Sin selección</td></tr>'; document.getElementById('caja-timeline').classList.add('d-none'); return; }

        document.getElementById('lista-ordenes').innerHTML = data.map(o => `
            <div class="orden-card ${o.estadoGlobal === 'Cerrado' ? 'orden-cerrada' : ''}" onclick="verTareas('${o.id}')" id="card-${o.id}">
                <div class="d-flex justify-content-between align-items-center mb-1"><span class="fw-bold" style="color:var(--ns-primary);">${o.id}</span></div>
                <small class="text-muted d-block text-truncate"><i class="bi bi-building me-1"></i>${o.cliente}</small>
            </div>`).join('');
    } catch (e) { }
}

async function verTareas(id) {
    currentOF = id; document.querySelectorAll('.orden-card').forEach(c => c.classList.remove('orden-activa')); const sc = document.getElementById(`card-${id}`); if (sc) sc.classList.add('orden-activa');
    const data = await (await fetch(`/api/ordenesfabricacion/${id}/tareas`)).json();
    const todasTareas = data.tareas; const estadoGlobal = data.estadoGlobal; const ahora = new Date(); const esAdmin = (user.departamento === 'TI' || user.puedeCancelarOF);

    document.getElementById('titulo-of').innerHTML = `<i class="bi bi-journal-text me-2 text-primary"></i>Expediente: ${id} ${estadoGlobal === 'Cerrado' ? '<span class="badge bg-success ms-2 fs-6">FINALIZADA</span>' : ''}`;
    const btnCerrar = document.getElementById('btnCerrarOrden'); if (esAdmin && estadoGlobal !== 'Cerrado') btnCerrar.classList.remove('d-none'); else btnCerrar.classList.add('d-none');

    // TIMELINE GRAFICO (LA PELOTITA)
    document.getElementById('caja-timeline').classList.remove('d-none');
    let timelineHTML = '';
    todasTareas.forEach((t, i) => {
        let ballClass = t.estatus === 'Completada' ? 'ball-completed' : (t.estatus === 'Pendiente' ? 'ball-pending' : '');
        let icon = t.estatus === 'Completada' ? 'bi-check-lg' : (t.estatus === 'Pendiente' ? 'bi-play-fill' : 'bi-lock-fill');
        let responsableStr = t.usuarioAsignado ? `<i class="bi bi-person-fill"></i> ${t.usuarioAsignado.split('@')[0]}` : t.departamento;

        timelineHTML += `
            <div class="timeline-item">
                <div class="timeline-ball ${ballClass}"><i class="bi ${icon}"></i></div>
                <div class="fw-bold text-dark small text-truncate px-2" title="${t.nombreTarea}">${t.nombreTarea}</div>
                <div class="text-muted" style="font-size:0.7rem;">${responsableStr}</div>
                ${i < todasTareas.length - 1 ? '<div class="timeline-line"></div>' : ''}
            </div>`;
    });
    document.getElementById('render-timeline').innerHTML = timelineHTML;

    // CANDADO PARA LA TABLA: Solo ves las tuyas a menos que seas admin
    let tareasVisibles = esAdmin ? todasTareas : todasTareas.filter(t =>
        (t.usuarioAsignado && t.usuarioAsignado === user.correo) ||
        (!t.usuarioAsignado && t.departamento && t.departamento.includes(user.departamento))
    );

    if (tareasVisibles.length === 0) {
        document.getElementById('tabla-tareas').innerHTML = `<tr><td colspan="5" class="py-5 text-muted"><i class="bi bi-shield-lock fs-1 d-block mb-2"></i>No tienes tareas asignadas a tu nombre.</td></tr>`; return;
    }

    document.getElementById('tabla-tareas').innerHTML = tareasVisibles.map(t => {
        const estaRetrasada = t.estatus === 'Pendiente' && ahora > new Date(t.fechaPlaneada);
        let btn = '--'; let estatusUI = '';

        if (t.estatus === 'Completada') estatusUI = `<span class="badge-ns badge-success">Completada</span>`;
        else if (t.estatus === 'Pendiente') estatusUI = estaRetrasada && estadoGlobal !== 'Cerrado' ? `<span class="badge-ns badge-danger">Retrasada</span>` : `<span class="badge-ns badge-warning">En Proceso</span>`;
        else estatusUI = `<span class="badge-ns badge-secondary">En Espera</span>`;

        if (estadoGlobal === 'Cerrado') {
            if (t.rutaEvidencia) btn = `<a href="${t.rutaEvidencia}" target="_blank" class="btn btn-sm btn-light border text-primary fw-bold"><i class="bi bi-download me-1"></i>Archivo</a>`;
        } else {
            if (t.estatus === 'Pendiente') {
                btn = `<button class="btn btn-sm text-white fw-bold px-3 shadow-sm rounded-2" style="background: var(--ns-primary);" onclick="abrirModalEvidencia(${t.id})"><i class="bi bi-pencil-square me-1"></i>Resolver</button>`;
            } else if (t.estatus === 'Completada') {
                let link = t.rutaEvidencia ? `<br><a href="${t.rutaEvidencia}" target="_blank" class="badge-ns badge-info mt-2 text-decoration-none d-inline-block"><i class="bi bi-cloud-download me-1"></i>Respaldo</a>` : '';
                btn = `<div class="text-success small fw-bold"><i class="bi bi-check-all fs-5 d-block m-0 lh-1"></i>${t.usuarioCompleto}</div>${link}`;
            }
        }
        return `<tr class="${estadoGlobal === 'Cerrado' ? 'opacity-75' : ''}">
                <td class="text-start ps-4">
                    <div class="fw-bold text-dark mb-1">${t.nombreTarea}</div>
                    <span class="badge bg-light text-secondary border"><i class="bi bi-tag-fill me-1"></i>${t.usuarioAsignado ? t.usuarioAsignado.split('@')[0] : t.departamento}</span>
                </td>
                <td class="small text-muted">${formatDate(t.fechaAsignacion)}</td><td class="small fw-semibold text-dark">${formatDate(t.fechaPlaneada)}</td>
                <td>${estatusUI}</td><td class="align-middle">${btn}</td></tr>`;
    }).join('');
}

async function forzarCierreOrden() { if (confirm(`¿Abortar y cerrar la orden ${currentOF}?`)) { await fetch(`/api/ordenesfabricacion/${currentOF}/cerrar`, { method: 'PUT' }); verTareas(currentOF); cargarDashboardGerencial(); cargarOrdenesHojaViajera(); } }
function toggleEvidencia() { const chk = document.getElementById('chk_evidencia').checked; const caja = document.getElementById('caja_evidencia'); if (chk) { caja.classList.remove('d-none'); document.getElementById('ev_archivo').required = true; } else { caja.classList.add('d-none'); document.getElementById('ev_archivo').required = false; document.getElementById('ev_archivo').value = ''; } }
function abrirModalEvidencia(idTarea) { document.getElementById('formEvidencia').reset(); document.getElementById('ev_tareaId').value = idTarea; document.getElementById('chk_evidencia').checked = false; toggleEvidencia(); const btn = document.getElementById('btnUploadEvidence'); btn.disabled = false; btn.innerHTML = '<i class="bi bi-check-all me-2"></i>Liberar Tarea'; modalEvidenciaObj.show(); }

async function enviarEvidencia(e) {
    e.preventDefault(); const btn = document.getElementById('btnUploadEvidence'); btn.disabled = true; btn.innerHTML = 'Enviando...'; const formData = new FormData(); formData.append('usuario', user.nombre); formData.append('notas', document.getElementById('ev_notas').value); if (document.getElementById('chk_evidencia').checked) { const arch = document.getElementById('ev_archivo'); if (arch.files.length > 0) formData.append('archivo', arch.files[0]); }
    try { await fetch(`/api/ordenesfabricacion/tareas/${document.getElementById('ev_tareaId').value}/completar`, { method: 'PUT', body: formData }); modalEvidenciaObj.hide(); verTareas(currentOF); cargarDashboardGerencial(); } catch (error) { alert("Error al conectar."); btn.disabled = false; btn.innerHTML = 'Reintentar'; }
}

// --- GESTIÓN USUARIOS Y DEPTOS ---
async function cargarAdminDepartamentos() { try { const res = await (await fetch('/api/catalogos/departamentos')).json(); document.getElementById('tabla-departamentos').innerHTML = res.map(d => `<tr><td><span class="text-muted small">#${d.id}</span></td><td class="text-start fw-bold text-dark">${d.nombre}</td><td><button class="btn btn-sm btn-light border text-danger" onclick="borrarDepto(${d.id})"><i class="bi bi-trash fs-6"></i></button></td></tr>`).join(''); } catch (e) { } }
async function guardarDepartamento() { const nom = document.getElementById('txtNuevoDepto').value.trim(); if (!nom) return; await fetch('/api/catalogos/departamentos', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ nombre: nom }) }); document.getElementById('txtNuevoDepto').value = ''; cargarAdminDepartamentos(); cargarCatalogosGlobales(); }
async function borrarDepto(id) { if (confirm("¿Borrar departamento?")) { await fetch(`/api/catalogos/departamentos/${id}`, { method: 'DELETE' }); cargarAdminDepartamentos(); cargarCatalogosGlobales(); } }

async function cargarListaUsuarios() { try { const res = await fetch('/api/usuarios'); listaUsrGlobal = await res.json(); document.getElementById('tabla-usuarios').innerHTML = listaUsrGlobal.map(u => `<tr><td class="text-start ps-3 fw-bold text-dark">${u.nombre}</td><td class="text-primary small">${u.correo}</td><td><span class="badge bg-light text-secondary border">${u.departamento}</span></td><td>${u.puedeAltaOF ? '<i class="bi bi-check-circle-fill text-success fs-5"></i>' : '<i class="bi bi-dash-circle text-muted"></i>'}</td><td>${u.puedeCancelarOF ? '<i class="bi bi-check-circle-fill text-success fs-5"></i>' : '<i class="bi bi-dash-circle text-muted"></i>'}</td><td><div class="btn-group shadow-sm"><button class="btn btn-sm btn-light border text-primary" onclick="editarUsuario(${u.id})"><i class="bi bi-pencil-square"></i></button><button class="btn btn-sm btn-light border text-danger" onclick="borrarUsuario(${u.id})"><i class="bi bi-trash"></i></button></div></td></tr>`).join(''); } catch (e) { } }
function abrirModalUsuario() { document.getElementById('formUsuario').reset(); document.getElementById('u_id').value = ''; document.getElementById('tituloModalUsuario').innerHTML = '<i class="bi bi-person-plus me-2"></i>Alta de Colaborador'; modalUsuarioObj.show(); }
function editarUsuario(id) { const u = listaUsrGlobal.find(x => x.id === id); if (!u) return; document.getElementById('u_id').value = u.id; document.getElementById('u_nombre').value = u.nombre; document.getElementById('u_correo').value = u.correo; document.getElementById('u_pass').value = u.password; const deptoSelect = document.getElementById('u_depto'); if (!Array.from(deptoSelect.options).some(opt => opt.value === u.departamento) && u.departamento) { deptoSelect.add(new Option(u.departamento, u.departamento)); } deptoSelect.value = u.departamento; document.getElementById('u_alta').checked = u.puedeAltaOF; document.getElementById('u_cancelar').checked = u.puedeCancelarOF; document.getElementById('tituloModalUsuario').innerHTML = '<i class="bi bi-person-lines-fill me-2"></i>Modificar Ficha'; modalUsuarioObj.show(); }
async function guardarUsuario(e) { e.preventDefault(); const finalId = document.getElementById('u_id').value ? parseInt(document.getElementById('u_id').value) : 0; const payload = { id: finalId, nombre: document.getElementById('u_nombre').value, correo: document.getElementById('u_correo').value, password: document.getElementById('u_pass').value, departamento: document.getElementById('u_depto').value, puedeAltaOF: document.getElementById('u_alta').checked, puedeCancelarOF: document.getElementById('u_cancelar').checked }; try { await fetch(finalId > 0 ? `/api/usuarios/${finalId}` : '/api/usuarios', { method: finalId > 0 ? 'PUT' : 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(payload) }); modalUsuarioObj.hide(); cargarListaUsuarios(); } catch (e) { alert("Error al guardar ficha."); } }
async function borrarUsuario(id) { if (confirm(`¿Eliminar a este usuario?`)) { await fetch(`/api/usuarios/${id}`, { method: 'DELETE' }); cargarListaUsuarios(); } }