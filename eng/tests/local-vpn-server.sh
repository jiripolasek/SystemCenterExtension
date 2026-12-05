#!/usr/bin/env bash
# WSL backend for Test-LocalVpn.ps1.
set -euo pipefail
export LC_ALL=C
umask 077

action=${1:?missing action}
id=${2:?missing test ID}
[[ "$id" =~ ^[0-9a-f]{10}$ ]] || exit 2
lab="/var/tmp/cmdpal-vpn-$id"
driver=$(realpath "$0")
server="$lab/app/usr/libexec/softether/vpnserver/vpnserver"
client="$lab/app/usr/libexec/softether/vpncmd/vpncmd"

fail() { echo "$*" >&2; exit 1; }

if [[ -e "$lab" || -L "$lab" ]]; then
    [[ ! -L "$lab" && -O "$lab" && "$(cat "$lab/owner")" == "$id" ]] || fail "Unexpected test directory: $lab"
elif [[ "$action" == start ]]; then
    mkdir -m 711 -- "$lab"
    echo "$id" > "$lab/owner"
elif [[ "$action" == stop ]]; then
    exit 0
else
    fail 'The local VPN servers are not set up. Run Start.'
fi

select_side() {
    side=$1
    case "$side" in
        A) octet=241; offset=25 ;;
        B) octet=242; offset=140 ;;
        *) fail 'Select VPN A or B.' ;;
    esac
    ns="scvpn-${side,,}-$id"
    link="sv${side,,}$id"
    data="$lab/$side"
}

inside() {
    ip netns exec "$ns" unshare --mount bash "$driver" "$1" "$id" "$side"
}

remove_server() {
    if [[ -f "$data/owns-namespace" && -e "/run/netns/$ns" ]]; then
        for signal in TERM KILL; do
            mapfile -t processes < <(ip netns pids "$ns")
            (( ${#processes[@]} )) || break
            kill -s "$signal" "${processes[@]}" 2>/dev/null || true
            for attempt in {1..20}; do [[ -z "$(ip netns pids "$ns")" ]] && break; sleep 0.1; done
        done
        [[ -z "$(ip netns pids "$ns")" ]] || fail "Could not stop test server $side."
        ip netns del "$ns"
    fi
    if [[ -f "$data/owns-link" ]] && ip link show "$link" >/dev/null 2>&1; then ip link del "$link"; fi
    if [[ -d "$data" ]]; then rm -r -- "$data"; fi
}

vpn() {
    "$client" 127.0.0.1:5555 /SERVER "/PASSWORD:$(cat "$lab/admin")" "$@"
}

checked() {
    local operation=$1
    shift
    if ! "$@" > "$data/command.log" 2>&1 || ! grep -Fq 'The command completed successfully.' "$data/command.log"; then
        fail "SoftEther could not complete $operation for VPN $side."
    fi
}

if [[ "$action" == boot || "$action" == disconnect ]]; then
    select_side "${3:-}"
    mount --make-rprivate /
    mount --bind "$data/lib" /var/lib
    mount --bind "$data/log" /var/log
    mount --bind "$data/run" /run
    mount --bind "$lab/app/usr/share" /usr/share
fi

case "$action" in
start)
    [[ "$(wslinfo --networking-mode)" == nat ]] || fail 'The local VPN test needs WSL 2 NAT networking.'
    if [[ ! -f "$lab/packages-ready" ]]; then
        install -d -o _apt -m 700 "$lab/download"
        (cd "$lab/download" && apt-get -o Acquire::http::Timeout=15 -o Acquire::Retries=1 download \
            softether-vpnserver softether-vpncmd softether-common) > "$lab/download.log"
        mkdir -p "$lab/app"
        for package in "$lab"/download/*.deb; do dpkg-deb -x "$package" "$lab/app"; done
        [[ -x "$server" && -x "$client" ]]
        touch "$lab/packages-ready"
    fi
    for secret in admin password; do
        if [[ ! -s "$lab/$secret" ]]; then openssl rand -hex 16 > "$lab/$secret"; fi
    done
    if [[ ! -s "$lab/psk" ]]; then openssl rand -hex 4 > "$lab/psk"; fi
    install -m 700 "$driver" "$lab/server.sh"
    cidr=$(ip -o -4 addr show dev eth0 scope global | awk 'NR == 1 {print $4}')
    host=$(ip -4 route show default dev eth0 | awk 'NR == 1 {print $3}')
    [[ -n "$host" && -n "$cidr" && "${cidr#*/}" -le 24 ]] || fail 'No suitable WSL NAT subnet on eth0.'
    local_ip=${cidr%/*}
    for name in A B; do
        select_side "$name"
        if [[ -s "$data/address" && -e "/run/netns/$ns" && -n "$(ip netns pids "$ns")" ]]; then continue; fi
        remove_server
        mkdir -p "$data/lib/softether" "$data/log/softether" "$data/run/softether"
        ip netns add "$ns"
        touch "$data/owns-namespace"
        ip -n "$ns" link set lo up
        inside boot

        # Pick an unused address on the private WSL switch before attaching the server.
        address=
        for attempt in {0..12}; do
            candidate="${local_ip%.*}.$((offset + 16#${id:0:2} % 80 + attempt))"
            [[ "$candidate" != "$local_ip" && "$candidate" != "$host" ]] || continue
            if ping -4 -n -c 1 -W 1 -I eth0 "$candidate" >/dev/null 2>&1; then continue; fi
            for probe in {1..16}; do
                case "$(ip -4 neigh show to "$candidate" dev eth0)" in
                    *lladdr*) break ;;
                    *FAILED*) address=$candidate; break ;;
                esac
                sleep 0.2
            done
            [[ -z "$address" ]] || break
        done
        [[ -n "$address" ]] || fail "No free address for VPN $side on the WSL switch."
        ip link add link eth0 name "$link" type ipvlan mode l2
        touch "$data/owns-link"
        ip link set "$link" netns "$ns"
        ip -n "$ns" link set "$link" up
        ip -n "$ns" addr add "$address/32" dev "$link"
        ip -n "$ns" route add "$host/32" dev "$link" src "$address"
        echo "$address" > "$data/address"
    done
    cat "$lab/A/address" "$lab/B/address"
    ;;
boot)
    "$server" start >/dev/null
    for attempt in {1..12}; do
        if "$client" 127.0.0.1:5555 /SERVER /CMD ServerInfo >/dev/null 2>&1; then break; fi
        sleep 1
    done
    checked admin "$client" 127.0.0.1:5555 /SERVER /CMD ServerPasswordSet "$(cat "$lab/admin")"
    for port in 443 992 1194; do checked listener vpn /CMD ListenerDisable "$port"; done
    checked IPsec vpn /CMD IPsecEnable /L2TP:yes /L2TPRAW:no /ETHERIP:no "/PSK:$(cat "$lab/psk")" /DEFAULTHUB:DEFAULT
    hub=(/ADMINHUB:DEFAULT /CMD)
    checked user vpn "${hub[@]}" UserCreate cmdpal /GROUP:none /REALNAME:none /NOTE:none
    checked password vpn "${hub[@]}" UserPasswordSet cmdpal "/PASSWORD:$(cat "$lab/password")"
    checked SecureNAT vpn "${hub[@]}" SecureNatEnable
    checked forwarding vpn "${hub[@]}" NatDisable
    mac="02-${id:0:2}-${id:2:2}-${id:4:2}-${id:6:2}-$side$side"
    checked gateway vpn "${hub[@]}" SecureNatHostSet "/MAC:$mac" "/IP:198.18.$octet.1" /MASK:255.255.255.0
    checked DHCP vpn "${hub[@]}" DhcpSet "/START:198.18.$octet.10" "/END:198.18.$octet.30" \
        /MASK:255.255.255.0 /EXPIRE:600 /GW:none /DNS:none /DNS2:none /DOMAIN:none /LOG:yes
    ;;
drop)
    select_side "${3:-}"
    inside disconnect
    ;;
disconnect)
    checked sessions vpn /ADMINHUB:DEFAULT /CMD SessionList
    mapfile -t sessions < <(awk -F'|' '$1 ~ /^Session Name/ {gsub(/^[[:space:]]+|[[:space:]]+$/, "", $2); if ($2 ~ /^SID-CMDPAL-/) print $2}' "$data/command.log")
    if (( ${#sessions[@]} == 0 )); then echo "VPN $side has no active server session."; exit 0; fi
    (( ${#sessions[@]} == 1 )) || fail "More than one test session is active on server $side."
    logs=("$data"/log/softether/server_log/vpn_*.log)
    log=${logs[-1]}
    [[ -f "$log" ]] || fail "No IPsec log for VPN $side."
    first=$((1 + $(wc -l < "$log")))
    checked disconnect vpn /ADMINHUB:DEFAULT /CMD SessionDisconnect "${sessions[0]}"
    echo "Server $side dropped the tunnel. Waiting for IPsec to release it..."
    for attempt in {1..40}; do
        if tail -n "+$first" "$log" | grep -Fq 'This IPsec Client is deleted.'; then exit 0; fi
        logs=("$data"/log/softether/server_log/vpn_*.log)
        if [[ "${logs[-1]}" != "$log" ]]; then log=${logs[-1]}; first=1; fi
        sleep 1
    done
    fail "VPN $side dropped, but its previous IPsec session has not finished releasing."
    ;;
hold)
    exec 9>"$lab/keeper.lock"
    flock -n 9 || exit 0
    while [[ -f "$lab/owner" && ! -f "$lab/stopping" ]]; do sleep 2; done
    ;;
stop)
    touch "$lab/stopping"
    for name in A B; do select_side "$name"; remove_server; done
    [[ "$(realpath -e "$lab")" == "/var/tmp/cmdpal-vpn-$id" && "$(cat "$lab/owner")" == "$id" ]]
    rm -r -- "$lab"
    ;;
password|psk) cat "$lab/$action" ;;
*) fail "Unknown server action: $action" ;;
esac
