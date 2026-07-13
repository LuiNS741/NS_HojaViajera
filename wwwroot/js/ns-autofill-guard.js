(function () {
    const SELECTORES_BUSQUEDA = [
        '#txtBuscar',
        '#buscarActivas',
        '#buscarTodas',
        'input[placeholder*="Buscar"]',
        'input[placeholder*="buscar"]'
    ];

    function esBuscador(input) {
        if (!input) return false;

        const id = (input.id || '').toLowerCase();
        const placeholder = (input.getAttribute('placeholder') || '').toLowerCase();
        const name = (input.getAttribute('name') || '').toLowerCase();

        return id.includes('buscar') ||
            id.includes('txtbuscar') ||
            placeholder.includes('buscar') ||
            name.includes('buscar') ||
            name.includes('busqueda');
    }

    function debeLimpiarse(input) {
        if (!input || !esBuscador(input)) return false;

        const valor = String(input.value || '').trim();

        // Los correos no deben operar como filtros en pantallas de tareas.
        // Esto evita que Chrome/Edge autollené el buscador y oculte tareas reales.
        return valor.includes('@');
    }

    function limpiarInput(input) {
        if (!debeLimpiarse(input)) return false;

        input.value = '';
        input.dispatchEvent(new Event('input', { bubbles: true }));
        input.dispatchEvent(new Event('change', { bubbles: true }));

        return true;
    }

    function protegerInput(input) {
        if (!input || input.dataset.nsAutofillGuard === '1') return;
        if (!esBuscador(input)) return;

        input.dataset.nsAutofillGuard = '1';

        input.setAttribute('autocomplete', 'new-password');
        input.setAttribute('autocorrect', 'off');
        input.setAttribute('autocapitalize', 'off');
        input.setAttribute('spellcheck', 'false');
        input.setAttribute('data-lpignore', 'true');
        input.setAttribute('data-form-type', 'other');

        input.addEventListener('focus', limpiarYRenderizar);
        input.addEventListener('input', limpiarYRenderizar);
        input.addEventListener('change', limpiarYRenderizar);
        input.addEventListener('keydown', function () {
            setTimeout(limpiarYRenderizar, 0);
        });
    }

    function obtenerBuscadores() {
        const encontrados = [];

        SELECTORES_BUSQUEDA.forEach(selector => {
            document.querySelectorAll(selector).forEach(input => {
                if (esBuscador(input) && !encontrados.includes(input)) {
                    encontrados.push(input);
                }
            });
        });

        return encontrados;
    }

    function ejecutarRenderizadores() {
        try { if (typeof window.renderTareas === 'function') window.renderTareas(); } catch { }
        try { if (typeof window.renderActivas === 'function') window.renderActivas(); } catch { }
        try { if (typeof window.renderTodas === 'function') window.renderTodas(); } catch { }
        try { if (typeof window.aplicarFiltros === 'function') window.aplicarFiltros(); } catch { }
    }

    function limpiarYRenderizar() {
        let cambio = false;

        obtenerBuscadores().forEach(input => {
            protegerInput(input);

            if (limpiarInput(input)) {
                cambio = true;
            }
        });

        if (cambio) {
            ejecutarRenderizadores();
        }
    }

    function iniciar() {
        obtenerBuscadores().forEach(protegerInput);
        limpiarYRenderizar();

        setTimeout(limpiarYRenderizar, 100);
        setTimeout(limpiarYRenderizar, 400);
        setTimeout(limpiarYRenderizar, 1000);
        setTimeout(limpiarYRenderizar, 2000);

        // Algunos navegadores inyectan autofill después del render inicial.
        setInterval(limpiarYRenderizar, 1500);
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', iniciar);
    } else {
        iniciar();
    }
})();