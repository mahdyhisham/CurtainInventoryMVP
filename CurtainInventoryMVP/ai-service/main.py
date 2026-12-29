from fastapi import FastAPI, UploadFile, File, HTTPException
from PIL import Image
import hashlib
import io
import os
from pathlib import Path
import torch
import open_clip

app = FastAPI(title="Curtain Inventory AI", version="0.2.0")
model = None
preprocess = None
device = "cuda" if torch.cuda.is_available() else "cpu"
cache_dir = Path(__file__).resolve().parent / "embedding-cache"
cache_dir.mkdir(parents=True, exist_ok=True)

if hasattr(torch, "set_num_threads"):
    torch.set_num_threads(max(1, min(8, os.cpu_count() or 1)))

@app.on_event("startup")
def load_model():
    global model, preprocess
    # Downloads the pretrained weights on first run; after that they are cached locally.
    model, _, preprocess = open_clip.create_model_and_transforms(
        "ViT-B-32", pretrained="laion2b_s34b_b79k"
    )
    model = model.to(device).eval()

def image_tensor(data: bytes):
    try:
        img = Image.open(io.BytesIO(data)).convert("RGB")
        return preprocess(img).unsqueeze(0)
    except Exception as exc:
        raise HTTPException(status_code=400, detail=f"Invalid image: {exc}")

@app.get("/health")
def health():
    return {"status": "ok", "model_loaded": model is not None, "device": device}

def cache_path(image_hash: str) -> Path:
    return cache_dir / f"{image_hash}.pt"


def get_cached_embedding(image_hash: str):
    path = cache_path(image_hash)
    if not path.exists():
        return None
    try:
        embedding = torch.load(path, map_location="cpu", weights_only=True)
        return embedding.to(device)
    except Exception:
        path.unlink(missing_ok=True)
        return None


def save_embedding(image_hash: str, embedding):
    torch.save(embedding.detach().cpu(), cache_path(image_hash))


async def encode_references(references: list[UploadFile]):
    metadata = []
    embeddings = []
    uncached_images = []
    uncached_hashes = []
    uncached_metadata = []

    for ref in references:
        parts = ref.filename.split("|", 2)
        if len(parts) != 3:
            continue
        code, name, _ = parts
        data = await ref.read()
        if not data:
            continue

        image_hash = hashlib.sha256(data).hexdigest()
        cached = get_cached_embedding(image_hash)
        if cached is not None:
            embeddings.append(cached.cpu())
            metadata.append((code, name))
        else:
            uncached_images.append(image_tensor(data).squeeze(0).cpu())
            uncached_hashes.append(image_hash)
            uncached_metadata.append((code, name))

    if uncached_images:
        batch_size = 32
        for start in range(0, len(uncached_images), batch_size):
            batch_images = uncached_images[start:start + batch_size]
            batch = torch.cat([tensor.unsqueeze(0) for tensor in batch_images], dim=0).to(device)
            with torch.inference_mode():
                batch_embeddings = model.encode_image(batch)
                batch_embeddings /= batch_embeddings.norm(dim=-1, keepdim=True)
            batch_embeddings = batch_embeddings.cpu()

            for offset, embedding in enumerate(batch_embeddings):
                index = start + offset
                code, name = uncached_metadata[index]
                save_embedding(uncached_hashes[index], embedding)
                embeddings.append(embedding)
                metadata.append((code, name))

    if not embeddings:
        return None, []
    return torch.stack(embeddings).to(device), metadata


@app.post("/index")
async def index(references: list[UploadFile] = File(...)):
    if model is None:
        raise HTTPException(status_code=503, detail="AI model is not loaded.")
    await encode_references(references)
    return {"success": True, "cached": len(list(cache_dir.glob("*.pt")))}


@app.post("/match")
async def match(query: UploadFile = File(...), references: list[UploadFile] = File(...)):
    if model is None:
        raise HTTPException(status_code=503, detail="AI model is not loaded.")
    if not references:
        raise HTTPException(status_code=400, detail="No reference images were supplied.")

    query_bytes = await query.read()
    q = image_tensor(query_bytes).to(device)

    r_features, metadata = await encode_references(references)
    if r_features is None:
        raise HTTPException(status_code=400, detail="No valid reference images.")

    with torch.inference_mode():
        q_features = model.encode_image(q)
        q_features /= q_features.norm(dim=-1, keepdim=True)
        scores = (q_features @ r_features.T).squeeze(0).cpu().tolist()

    ranked = sorted(zip(scores, metadata), key=lambda x: x[0], reverse=True)[:3]
    results = [
        {"filename": name, "product_code": code,
         "similarity": round(max(0.0, min(1.0, float(score))), 4)}
        for score, (code, name) in ranked
    ]
    return {"success": True, "matches": results, "message": None}
