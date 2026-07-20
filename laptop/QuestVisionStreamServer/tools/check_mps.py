"""Report whether the active Python environment can run PyTorch on Apple MPS."""

import platform
import sys

import torch


print(f"python={sys.executable}")
print(f"platform={platform.platform()}")
print(f"torch={torch.__version__}")
print(f"mps_built={torch.backends.mps.is_built()}")
print(f"mps_available={torch.backends.mps.is_available()}")

if torch.backends.mps.is_available():
    value = (torch.ones((1024, 1024), device="mps") * 2).sum().item()
    print(f"mps_smoke_sum={value:.0f}")
else:
    print("MPS is unavailable. Do not run the local diffusion processor; use FarmShare or repair this environment.")
