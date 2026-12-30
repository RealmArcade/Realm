import json
import time


def emit(payload):
    print("REALM_BENCHMARK_RESULT " + json.dumps(payload), flush=True)


def synchronize(torch, device):
    if device.type == "cuda":
        torch.cuda.synchronize(device)
    elif device.type == "xpu":
        torch.xpu.synchronize(device)
    elif device.type == "mps":
        torch.mps.synchronize(device)


def select_device(torch, result):
    if torch.cuda.is_available():
        result["backend"] = "cuda"
        return torch.device("cuda")
    if hasattr(torch, "xpu") and torch.xpu.is_available():
        result["backend"] = "xpu"
        return torch.device("xpu")
    if hasattr(torch.backends, "mps") and torch.backends.mps.is_available():
        result["backend"] = "mps"
        return torch.device("mps")
    result["backend"] = "cpu"
    return torch.device("cpu")


def read_device_info(torch, device, result):
    try:
        if device.type == "cuda":
            properties = torch.cuda.get_device_properties(device)
            result["device"] = properties.name
            result["vram_mb"] = int(properties.total_memory // (1024 * 1024))
        elif device.type == "xpu":
            properties = torch.xpu.get_device_properties(device)
            result["device"] = getattr(properties, "name", "Intel GPU")
            result["vram_mb"] = int(getattr(properties, "total_memory", 0) // (1024 * 1024))
        elif device.type == "mps":
            result["device"] = "Apple GPU"
            if hasattr(torch, "mps") and hasattr(torch.mps, "recommended_max_memory"):
                result["vram_mb"] = int(torch.mps.recommended_max_memory() // (1024 * 1024))
    except Exception:
        pass


def create_scaled_mm_runner(torch, device, size, result, dtype_names, scale_dtype_names, block_size):
    scale_dtype = None
    for scale_name in scale_dtype_names:
        candidate = getattr(torch, scale_name, None)
        if candidate is not None:
            scale_dtype = candidate
            break
    if scale_dtype is None:
        return None

    for dtype_name in dtype_names:
        dtype = getattr(torch, dtype_name, None)
        if dtype is None:
            continue
        try:
            left = torch.randint(0, 256, (size, size // 2), device=device, dtype=torch.uint8).view(dtype)
            right = torch.randint(0, 256, (size, size // 2), device=device, dtype=torch.uint8).view(dtype).t()
            scale_a = torch.ones((size, size // block_size), device=device, dtype=scale_dtype)
            scale_b = torch.ones((size, size // block_size), device=device, dtype=scale_dtype)

            def run(left=left, right=right, scale_a=scale_a, scale_b=scale_b):
                return torch._scaled_mm(left, right, scale_a=scale_a, scale_b=scale_b, out_dtype=torch.bfloat16)

            run()
            synchronize(torch, device)
            result["dtype"] = dtype_name
            return run
        except Exception:
            continue
    return None


def create_fp4_runner(torch, device, size, result):
    return create_scaled_mm_runner(
        torch,
        device,
        size,
        result,
        ("float4_e2m1fn_x2",),
        ("float8_e4m3fn", "float8_e8m0fnu"),
        16,
    )


def create_fp8_runner(torch, device, size, result):
    for dtype_name in ("float8_e4m3fn", "float8_e4m3fnuz"):
        dtype = getattr(torch, dtype_name, None)
        if dtype is None:
            continue
        try:
            left = torch.randn(size, size, device=device, dtype=torch.bfloat16).to(dtype)
            right = torch.randn(size, size, device=device, dtype=torch.bfloat16).to(dtype).t()
            scale = torch.tensor(1.0, device=device, dtype=torch.float32)

            def run(left=left, right=right, scale=scale):
                return torch._scaled_mm(left, right, scale_a=scale, scale_b=scale, out_dtype=torch.bfloat16)

            run()
            synchronize(torch, device)
            result["dtype"] = dtype_name
            return run
        except Exception:
            continue
    return None


def create_fallback_runner(torch, device, size, result):
    dtype = torch.float32 if device.type == "cpu" else torch.float16
    left = torch.randn(size, size, device=device, dtype=dtype)
    right = torch.randn(size, size, device=device, dtype=dtype)

    def run(left=left, right=right):
        return torch.matmul(left, right)

    run()
    synchronize(torch, device)
    result["dtype"] = "float32" if device.type == "cpu" else "float16"
    return run


def main():
    result = {
        "ok": False,
        "tflops": 0.0,
        "vram_mb": 0,
        "device": "",
        "backend": "",
        "dtype": "",
        "low_accuracy": False,
    }
    try:
        import torch
    except Exception as error:
        result["error"] = str(error)
        emit(result)
        return

    try:
        device = select_device(torch, result)
        read_device_info(torch, device, result)
        size = 4096 if device.type in ("cuda", "xpu") else (2048 if device.type == "mps" else 512)
        runner = None
        if device.type in ("cuda", "xpu"):
            runner = create_fp4_runner(torch, device, size, result)
            if runner is None:
                runner = create_fp8_runner(torch, device, size, result)
        if runner is None:
            runner = create_fallback_runner(torch, device, size, result)
        flops_per_run = 2.0 * size * size * size
        batch = 1 if device.type in ("cpu", "mps") else 4

        warmup_end = time.perf_counter() + 1.0
        while time.perf_counter() < warmup_end:
            runner()
        synchronize(torch, device)

        start = time.perf_counter()
        window_start = start
        window_flops = 0.0
        total_flops = 0.0
        samples = []
        while True:
            for _ in range(batch):
                runner()
            synchronize(torch, device)
            now = time.perf_counter()
            window_flops += flops_per_run * batch
            total_flops += flops_per_run * batch
            if now - start >= 10.0:
                if now > window_start:
                    samples.append(window_flops / (now - window_start))
                elapsed = now - start
                break
            if now - window_start >= 0.5:
                if now - start >= 1.0:
                    samples.append(window_flops / (now - window_start))
                window_flops = 0.0
                window_start = now

        tflops = total_flops / elapsed / 1e12 if elapsed > 0.0 else 0.0
        result["tflops"] = round(tflops, 3)
        result["ok"] = tflops > 0.0
        if len(samples) >= 3:
            fastest = max(samples)
            slowest = min(samples)
            result["low_accuracy"] = fastest > 0.0 and slowest < fastest * 0.70
    except Exception as error:
        result["error"] = str(error)
    emit(result)


main()
