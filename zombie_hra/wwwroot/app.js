const ctx = document.getElementById('gameCanvas').getContext('2d');
const chunkSize = 40;
let mapData = null;
let lastLogs = [];
const hiddenCategories = new Set();

const colors = { 3: '#228B22', 2: '#9ACD32', 1: '#DAA520', 0: '#696969', 4: '#1E90FF', 5: '#DC143C' };

async function init() {
    const mapRes = await fetch('/api/map');
    mapData = await mapRes.json();
    await updateState();
}

async function loadScenario() {
    const name = document.getElementById('scenarioSelect').value;
    await fetch(`/api/scenario?name=${encodeURIComponent(name)}`, { method: 'POST' });
    await init();
}

async function updateState() {
    const res = await fetch('/api/state');
    const state = await res.json();

    if (typeof state.useLlm === 'boolean') {
        updateLlmButton(state.useLlm);
    }

    document.getElementById('tickDisplay').innerText = `Tick: ${state.tick}`;
    drawMap();
    drawCamps(state.camps);
    drawParties(state.parties);
    updateUI(state.parties, state.camps);
    updateLogs(state.logs);
}

async function toggleLlm() {
    const btn = document.getElementById('btnToggleLlm');
    btn.disabled = true;
    try {
        const res = await fetch('/api/toggle-llm', { method: 'POST' });
        const data = await res.json();
        updateLlmButton(data.useLlm);
    } catch (err) {
        console.error('Chyba při přepínání LLM:', err);
    } finally {
        btn.disabled = false;
    }
}

function updateLlmButton(isEnabled) {
    const btn = document.getElementById('btnToggleLlm');
    if (!btn) return;

    if (isEnabled) {
        btn.textContent = '🤖 LLM: ZAP';
        btn.className = 'btn-llm-on';
    } else {
        btn.textContent = '⚙️ LLM: VYP (Offline)';
        btn.className = 'btn-llm-off';
    }
}

async function sendTick(count) {
    await fetch(`/api/tick?count=${count}`, { method: 'POST' });
    await updateState();
}

function drawMap() {
    if (!mapData) return;
    for (let x = 0; x < 16; x++) {
        for (let y = 0; y < 16; y++) {
            ctx.fillStyle = colors[mapData[x][y]] || '#000';
            ctx.fillRect(x * chunkSize, y * chunkSize, chunkSize, chunkSize);
            ctx.strokeStyle = 'rgba(0,0,0,0.3)';
            ctx.strokeRect(x * chunkSize, y * chunkSize, chunkSize, chunkSize);
        }
    }
}

function drawCamps(camps) {
    if (!camps || camps.length === 0) return;

    ctx.font = '14px sans-serif';
    ctx.textAlign = 'right';
    ctx.textBaseline = 'top';

    camps.forEach(c => {
        const px = (c.x + 1) * chunkSize - 3;
        const py = c.y * chunkSize + 2;

        ctx.save();
        if (c.isAbandoned) {
            ctx.globalAlpha = 0.55;
            ctx.fillText('🏚️', px, py);
        } else {
            const icons = (c.structureIcons && c.structureIcons.length > 0)
                ? c.structureIcons.join('')
                : '🏕️';
            ctx.fillText(icons, px, py);
        }
        ctx.restore();
    });
}

function drawParties(parties) {
    parties.forEach(p => {
        const aliveMembers = p.members.filter(m => m.state !== 'Dead');
        if (aliveMembers.length === 0) return;

        const isGroup = aliveMembers.length > 1;
        const px = (p.chunkX * chunkSize) + (chunkSize / 2);
        const py = (p.chunkY * chunkSize) + (chunkSize / 2);


        ctx.fillStyle = p.detachmentType === 'Caravan' ? '#10b981'
            : p.detachmentType === 'Raider' ? '#dc2626'
                : p.isExpedition ? '#f59e0b'
                    : (isGroup ? '#007acc' : 'red');
        ctx.beginPath();
        ctx.arc(px, py, isGroup ? 10 : 8, 0, Math.PI * 2);
        ctx.fill();

        ctx.lineWidth = 2;
        ctx.strokeStyle = 'white';
        ctx.stroke();

        if (isGroup) {
            ctx.fillStyle = 'white';
            ctx.font = 'bold 12px Arial';
            ctx.textAlign = 'center';
            ctx.textBaseline = 'middle';
            ctx.fillText(aliveMembers.length, px, py);
        }

        ctx.fillStyle = 'white';
        ctx.font = '12px Arial';
        ctx.textAlign = 'left';
        ctx.textBaseline = 'alphabetic';
        const label = isGroup ? `${aliveMembers[0].name}'s Party` : aliveMembers[0].name;
        ctx.fillText(label, (p.chunkX * chunkSize) + 2, (p.chunkY * chunkSize) - 6);
    });
}

function toggleDetails(entityId) {
    const detailsDiv = document.getElementById(`details-${entityId}`);
    if (detailsDiv.style.display === 'block') {
        detailsDiv.style.display = 'none';
    } else {
        detailsDiv.style.display = 'block';
    }
}

function toggleLogFilter(category, btn) {
    if (hiddenCategories.has(category)) {
        hiddenCategories.delete(category);
        btn.classList.remove('inactive');
    } else {
        hiddenCategories.add(category);
        btn.classList.add('inactive');
    }
    renderLogs();
}

function updateLogs(logs) {
    lastLogs = logs || [];
    renderLogs();
}

function renderLogs() {
    const panel = document.getElementById('eventLogPanel');
    const filtered = lastLogs.filter(log => !hiddenCategories.has(log.category));

    if (filtered.length === 0) {
        panel.innerHTML = '<em>Žádné události pro vybrané filtry...</em>';
        return;
    }

    let html = '';
    filtered.forEach(log => {
        html += `
            <div class="global-log-entry cat-${log.category}">
                <span class="global-log-tick">[T${log.tick}]</span>
                <span class="global-log-cat">[${log.category}]</span>
                <span>${log.message}</span>
            </div>
        `;
    });
    panel.innerHTML = html;
}

function updateUI(parties, camps) {
    const list = document.getElementById('entitiesList');
    list.innerHTML = '';

    const govIcons = { Solo: '🐺', Democracy: '⚖️', Autocracy: '👑' };
    const roleIcons = { Leader: '👑', Member: '👤', Slave: '⛓️' };
    const campRoleIcons = { Farmer: '🌾', Crafter: '🔨', Looter: '🎒', Guard: '🛡️' };

    const fmtSkill = (icon, label, val) =>
        `<span title="${label}" class="${val >= 4 ? 'skill-high' : ''}">${icon}${val}</span>`;

    parties.forEach(p => {
        const aliveCount = p.members.filter(m => m.state !== 'Dead').length;
        if (aliveCount === 0) return;

        const govIcon = govIcons[p.governance] || '';
        const govBadge = `<span class="badge gov-${p.governance}">${govIcon} ${p.governance}</span>`;

        const homeText = (p.homeChunkX !== null && p.homeChunkX !== undefined)
            ? `🏕️ Tábor: [${p.homeChunkX}, ${p.homeChunkY}]`
            : '🧭 Kočovníci';

        const weightClass = p.isOverloaded ? 'weight-warn' : '';
        const weightText = `<span class="${weightClass}">🎒 ${p.carryWeight} / ${p.maxCarryWeight} kg</span>`;

        const goalHtml = p.shortTermGoal
            ? `<div class="goal-banner ${p.shortTermGoal.isCrisis ? 'crisis' : ''}">
                   ${p.shortTermGoal.isCrisis ? '⚠️' : '⚡'} ${p.shortTermGoal.text}
               </div>`
            : '';

        let projectHtml = '';
        if (p.project) {
            const missingText = p.project.missing && p.project.missing.length > 0
                ? `Chybí: ${p.project.missing.join(', ')}`
                : 'Všechny suroviny dodány – probíhá stavba';

            projectHtml = `
                <div class="project-box">
                    <div style="display:flex; justify-content:space-between;">
                        <strong>🏗️ ${p.project.name}</strong>
                        <span>${p.project.progress}%</span>
                    </div>
                    <div class="progress-track">
                        <div class="progress-fill" style="width:${p.project.progress}%"></div>
                    </div>
                    <div class="project-missing">${missingText}</div>
                </div>
            `;
        }

        // Přehled tábora (jen u hlavní usazené skupiny, ne u výpravy)
        let campHtml = '';
        if (!p.isExpedition && p.homeChunkX !== null && p.homeChunkX !== undefined && camps) {
            const camp = camps.find(c => c.x === p.homeChunkX && c.y === p.homeChunkY);
            if (camp) {
                const details = camp.structureDetails || [];
                const powerWarn = details.some(s => s.integrity > 0 && s.isStaffed && !s.isPowered);
                const powerClass = powerWarn ? 'metric-warn' : (camp.powerProduced > 0 ? 'metric-ok' : '');
                const trapText = camp.hordeReduction > 0 ? ` | 🪤 -${camp.hordeReduction}` : '';

                let structuresHtml = '';
                if (details.length > 0) {
                    structuresHtml = `<div class="structure-list">` + details.map(s => {
                        const intClass = s.integrity >= 80 ? 'int-good' : (s.integrity >= 40 ? 'int-mid' : 'int-low');
                        const inactiveClass = s.isFunctional ? '' : 'struct-inactive';

                        let statusParts = [];
                        if (s.requiresStaffing) {
                            const namesTitle = s.workerNames && s.workerNames.length > 0
                                ? `Obsluha: ${s.workerNames.join(', ')}`
                                : `Chybí obsluha (${s.staffingRole || 'Any'})`;
                            const staffClass = s.isStaffed ? 'staff-ok' : 'staff-missing';
                            statusParts.push(`<span class="${staffClass}" title="${namesTitle}">👷 ${s.workers}/${s.maxWorkers}</span>`);
                        } else {
                            statusParts.push(`<span class="staff-passive" title="Pasivní budova">pasivní</span>`);
                        }

                        if (!s.isPowered && s.isStaffed && s.integrity > 0) {
                            statusParts.push(`<span class="power-missing" title="Nedostatek elektřiny">🔌 bez proudu</span>`);
                        }
                        if (s.fuelMaxTicks > 0 && s.integrity > 0) {
                            if (!s.hasFuel) {
                                statusParts.push(`<span class="power-missing" title="Došlo palivo">⛽ bez paliva</span>`);
                            } else {
                                const pct = Math.round((s.fuelTicks / s.fuelMaxTicks) * 100);
                                const fuelClass = pct <= 25 ? 'power-missing' : 'staff-ok';
                                statusParts.push(`<span class="${fuelClass}" title="Stav nádrže (${s.fuelTicks}/${s.fuelMaxTicks} tahů)">⛽ ${pct}%</span>`);
                            }
                        }

                        return `
                            <div class="structure-item ${inactiveClass}">
                                <span class="structure-name">${s.icon} ${s.name}</span>
                                <span class="structure-meta">
                                    ${statusParts.join(' ')}
                                    <span class="${intClass}">${s.integrity}%</span>
                                </span>
                            </div>
                        `;
                    }).join('') + `</div>`;
                } else {
                    structuresHtml = `<div class="structure-empty">Zatím žádné budovy</div>`;
                }

                campHtml = `
                    <div class="camp-box">
                        <div class="camp-box-header">
                            <strong>🏕️ ${camp.name}</strong>
                            <span class="camp-cap">Budovy: ${details.length}/${camp.maxStructures}</span>
                        </div>
                        <div class="camp-metrics">
                            <span title="Celková obrana (posádka + budovy)">🛡️ ${camp.totalDefense} (+${camp.defenseBonus})${trapText}</span>
                            <span class="${powerClass}" title="Spotřeba / Výroba elektřiny">⚡ ${camp.powerConsumed}/${camp.powerProduced}</span>
                            <span title="Úroveň ošetřovny">🏥 ${camp.medicalLevel}</span>
                            <span title="Hygiena">🧼 ${camp.hygieneLevel}</span>
                            <span title="Kapacita lůžek">🛏️ ${camp.bedCapacity}</span>
                            <span title="Předměty ve skladu (z toho jídlo)">📦 ${camp.storageCount} (🥫${camp.foodCount})</span>
                            <span title="Chlazení potravin (0=žádné, 1=2x, 2=5x, 3+=mrazák)">❄️ ${camp.coldStorage || 0}</span>
                        </div>
                        ${structuresHtml}
                    </div>
                `;
            }
        }

        const partyTitle = p.detachmentType === 'Caravan' ? `🐫 Obchodní karavana (${aliveCount})`
            : p.detachmentType === 'Raider' ? `⚔️ Nájezdní oddíl (${aliveCount})`
                : p.isExpedition ? `🧭 Výprava (${aliveCount})`
                    : (aliveCount > 1 ? `Skupina (${aliveCount} členů)` : 'Samotář');

        let html = `<div class="party-card">`;
        html += `<div class="party-header">
                    ${partyTitle}
                    ${govBadge}
                    <div class="party-meta">
                        <span>Pozice: [${p.chunkX}, ${p.chunkY}] | ${homeText}</span>
                        ${weightText}
                    </div>
                    ${goalHtml}
                    ${projectHtml}
                    ${campHtml}
                 </div>`;

        p.members.forEach(e => {
            const deadClass = e.state === 'Dead' ? 'dead' : '';
            const roleIcon = roleIcons[e.role] || '';
            const roleBadge = `<span class="badge role-${e.role}">${roleIcon} ${e.role}</span>`;

            const campRoleBadge = (e.campRole && e.campRole !== 'Unassigned')
                ? `<span class="badge camp-role-${e.campRole}">${campRoleIcons[e.campRole] || ''} ${e.campRole}</span>`
                : '';

            const traitsHtml = (e.traits && e.traits.length > 0)
                ? `<div class="trait-list">${e.traits.map(t => `<span class="trait-badge">${t}</span>`).join('')}</div>`
                : '';

            const skillsHtml = e.skills
                ? `<div class="skill-bar">
                       ${fmtSkill('⚔️', 'Combat', e.skills.combat)}
                       ${fmtSkill('🩺', 'Medicine', e.skills.medicine)}
                       ${fmtSkill('🔍', 'Scavenging', e.skills.scavenging)}
                       ${fmtSkill('🛠️', 'Crafting', e.skills.crafting)}
                       ${fmtSkill('💬', 'Charisma', e.skills.charisma)}
                   </div>`
                : '';

            const conditionsHtml = (e.conditions && e.conditions.length > 0)
                ? `<div class="condition-list">${e.conditions.map(c =>
                    `<span class="condition-badge ${c.treated ? 'cond-treated' : 'cond-untreated'}">${c.treated ? '🩹' : '🩸'} ${c.name} (${c.severity}%)</span>`
                ).join('')}</div>`
                : '';

            const healthLine = e.state === 'Dead'
                ? `💀 Příčina smrti: ${e.causeOfDeath || 'Neznámá'}`
                : `🩸 Krev: ${e.blood}% | Sytost: ${e.satiety} | Odvaha: ${e.courage} | Zoufalství: ${e.despair}`;

            let relHtml = e.relationships.length > 0 ? `<strong>Vztahy:</strong><br>` : '';
            e.relationships.forEach(r => {
                relHtml += `<div class="rel-entry"><span>${r.targetName}</span> <span><span class="rel-trust">T:${r.trust}</span> <span class="rel-respect">R:${r.respect}</span></span></div>`;
            });

            let memHtml = e.memory.length > 0 ? `<br><strong>Deník (posledních 5):</strong><br>` : '<em>Zatím žádné vzpomínky...</em>';
            e.memory.slice(-5).reverse().forEach(m => {
                memHtml += `<div class="log-entry"><span class="log-tick">[Tick ${m.tick}]</span> ${m.desc}</div>`;
            });

            html += `
                <div class="entity-card ${deadClass}" onclick="toggleDetails('${e.id}')">
                    <strong>${e.name}</strong> (${e.archetype}) ${roleBadge} ${campRoleBadge}
                    ${traitsHtml}
                    ${skillsHtml}
                    ${conditionsHtml}
                    ${healthLine}<br>
                        ⚔️ ${e.weapon} | 🛡️ ${e.armor} | 🎒 ${e.backpack} (${e.carryWeight}/${e.maxCarryWeight} kg)<br>
                    <em>Stav: ${e.state}</em>

                    <div id="details-${e.id}" class="entity-details">
                        ${relHtml}
                        ${memHtml}
                    </div>
                </div>
            `;
        });

        html += `</div>`;
        list.innerHTML += html;
    });
}

init();