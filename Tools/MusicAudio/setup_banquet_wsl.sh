#!/usr/bin/env bash
set -euo pipefail

repo="${MAESTRINI_BANQUET_REPO:-$HOME/AI-LAB/repos/query-bandit}"
python="${MAESTRINI_BANQUET_PYTHON:-$HOME/AI-LAB/venvs/audio-banquet/bin/python}"
checkpoint="${MAESTRINI_BANQUET_CHECKPOINT:-/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Audio/Banquet/ev-pre-aug.ckpt}"
revision="79ed5bb75e5c3a40cd319d9d990cee913fc65c26"
passt_name="openmic-passt-s-f128-10sec-p16-s10-ap.85.pt"
passt_url="https://github.com/kkoutini/PaSST/releases/download/v0.0.5/$passt_name"
checkpoint_url="https://zenodo.org/records/13694558/files/ev-pre-aug.ckpt"
check_only=0
download_weights=0

usage() {
    printf '%s\n' 'Uso: bash setup_banquet_wsl.sh [--check | --download-weights]' \
        'As variáveis MAESTRINI_BANQUET_REPO, MAESTRINI_BANQUET_PYTHON e MAESTRINI_BANQUET_CHECKPOINT aceitam caminhos WSL absolutos.'
}

fail() { printf '%s\n' "$*" >&2; exit 1; }
for option in "$@"; do
    case "$option" in
        --check) check_only=1 ;;
        --download-weights) download_weights=1 ;;
        --help|-h) usage; exit 0 ;;
        *) usage >&2; fail "Opção desconhecida: $option" ;;
    esac
done
if (( check_only && download_weights )); then fail 'Escolha --check ou --download-weights.'; fi
for path in "$repo" "$python" "$checkpoint"; do
    [[ "$path" == /* ]] || fail "O caminho precisa ser absoluto no WSL: $path"
done

create_managed_venv() {
    local venv="$1" tools_dir uv_binary installer
    tools_dir="$(dirname "$venv")/.banquet-bootstrap"
    mkdir -p "$tools_dir"
    if command -v uv >/dev/null; then
        uv_binary="$(command -v uv)"
    else
        uv_binary="$tools_dir/bin/uv"
        if [[ ! -x "$uv_binary" ]]; then
            command -v curl >/dev/null || fail 'O Python separado precisa de curl para obter o uv oficial.'
            installer="$(mktemp "$tools_dir/uv-install.XXXXXX")"
            if ! curl -fsSL --retry 2 https://github.com/astral-sh/uv/releases/download/0.9.18/uv-installer.sh -o "$installer" ||
                ! XDG_CONFIG_HOME="$tools_dir/config" UV_INSTALL_DIR="$tools_dir/bin" UV_NO_MODIFY_PATH=1 sh "$installer"; then
                rm -f -- "$installer"
                fail 'Falha ao preparar o uv. Verifique o acesso a github.com no WSL.'
            fi
            rm -f -- "$installer"
        fi
    fi

    printf '%s\n' 'Preparando Python 3.12 exclusivo do BANQUET…'
    UV_PYTHON_INSTALL_DIR="$tools_dir/python" UV_CACHE_DIR="$tools_dir/cache" UV_PYTHON_BIN_DIR="$tools_dir/bin" \
        "$uv_binary" venv --python 3.12 --managed-python --seed --allow-existing "$venv" ||
        fail 'Falha ao preparar Python 3.12 com uv. Verifique o acesso a github.com e pypi.org no WSL.'
}

if (( !check_only )); then
    command -v git >/dev/null || fail 'Instale git no WSL para obter o código oficial.'
    if [[ ! -e "$repo" ]]; then
        mkdir -p "$(dirname "$repo")"
        temporary_repo=$(mktemp -d "$(dirname "$repo")/.query-bandit.XXXXXX")
        trap 'rm -rf -- "$temporary_repo"' EXIT
        git -C "$temporary_repo" init -q
        git -C "$temporary_repo" fetch --depth 1 https://github.com/kwatcharasupat/query-bandit.git "$revision"
        git -C "$temporary_repo" checkout --detach FETCH_HEAD
        mv -T -- "$temporary_repo" "$repo"
        trap - EXIT
    fi
    [[ -f "$repo/train.py" ]] || fail "Checkout BANQUET incompleto em $repo."

    if [[ ! -x "$python" ]]; then
        [[ "$python" == */bin/python ]] || fail 'Para criar o venv, o caminho de Python deve terminar em /bin/python.'
        bootstrap=""
        for candidate in python3.12 python3.11 python3.10 python3; do
            if command -v "$candidate" >/dev/null &&
                "$candidate" -c 'import sys; sys.exit(not ((3, 10) <= sys.version_info[:2] <= (3, 12)))'; then
                bootstrap="$candidate"
                break
            fi
        done
        venv="${python%/bin/python}"
        if [[ -n "$bootstrap" ]] && "$bootstrap" -m venv "$venv"; then
            printf 'Ambiente criado com %s\n' "$bootstrap"
        else
            create_managed_venv "$venv"
        fi
    fi

    "$python" -c 'import sys; sys.exit(not (sys.prefix != sys.base_prefix and (3, 10) <= sys.version_info[:2] <= (3, 12)))' ||
        fail "Use um ambiente virtual separado com Python 3.10 a 3.12 em $python."
    "$python" -m pip install --index-url https://download.pytorch.org/whl/cpu \
        'torch==2.5.1+cpu' 'torchaudio==2.5.1+cpu' 'torchvision==0.20.1+cpu'
    "$python" -m pip install 'numpy==1.26.4' 'scipy==1.14.1' 'soundfile==0.12.1' \
        'librosa==0.10.2.post1' 'pandas==2.2.3' 'pytorch-lightning==2.4.0' 'torchmetrics==1.4.3' \
        'omegaconf==2.3.0' 'hear21passt==0.0.26' 'timm==0.9.16' \
        'torch-audiomentations==0.11.1' 'tqdm==4.67.1'
fi

[[ -x "$python" ]] || fail "Python do BANQUET não encontrado: $python"
[[ -f "$repo/train.py" ]] || fail "Checkout BANQUET não encontrado: $repo"
cache=$(CONFIG_ROOT="$repo/config" PYTHONPATH="$repo" CUDA_VISIBLE_DEVICES="" "$python" - <<'PY'
from contextlib import redirect_stdout
from pathlib import Path
import sys

with redirect_stdout(sys.stderr):
    import torch
    import torchaudio
    import soundfile
    from train import inference_byoq

print(Path(torch.hub.get_dir()) / "checkpoints")
PY
)
printf 'Python e dependências verificados em %s\n' "$python"
passt="$cache/$passt_name"

download() {
    local destination="$1" url="$2" temporary
    if [[ -s "$destination" ]]; then return; fi
    mkdir -p "$(dirname "$destination")"
    temporary=$(mktemp "$(dirname "$destination")/.banquet-weight.XXXXXX")
    if ! curl --fail --location --retry 2 --output "$temporary" "$url"; then
        rm -f -- "$temporary"
        printf 'Baixe manualmente %s e guarde em %s\n' "$url" "$destination" >&2
        return 1
    fi
    mv -- "$temporary" "$destination"
}

if (( download_weights )); then
    command -v curl >/dev/null || fail 'Instale curl no WSL para baixar os pesos.'
    download "$passt" "$passt_url" || true
    download "$checkpoint" "$checkpoint_url" || true
fi

missing=0
if [[ ! -s "$passt" ]]; then
    printf 'Peso PaSST ausente em %s\n%s\n' "$passt" "$passt_url" >&2
    missing=1
fi
if [[ ! -s "$checkpoint" ]]; then
    printf 'Checkpoint BANQUET ausente em %s\n%s\n' "$checkpoint" "$checkpoint_url" >&2
    missing=1
fi
(( !missing )) || exit 2
printf '%s\n' 'Ambiente pronto para o teste no Panda.' "Repo: $repo" "Python: $python" "Checkpoint: $checkpoint"
