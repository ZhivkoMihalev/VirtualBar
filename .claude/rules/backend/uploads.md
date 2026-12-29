---
paths:
  - "VirtualBar.Infrastructure/Storage/**"
  - "**/*Upload*"
  - "**/BottleImage*.cs"
  - "**/BottleTransfer.cs"
  - "**/Distillery*.cs"
  - "**/News*.cs"
  - "**/ProductAdmin*.cs"
  - "**/User*.cs"
  - "**/WishList*.cs"
  - "VirtualBar.Web/src/lib/bottlePhotos.ts"
---

# Uploaded images

| Image | Folder under `/uploads/` | Limit |
|---|---|---|
| A bottle's photo | `bottles` | 10 MB |
| A news post's cover | `news` | 10 MB |
| A distillery's photo | `distilleries` | 10 MB (`DistilleryProfileLimits.MaxPhotoBytes`) |
| A catalog product's image | `products` | 10 MB (`ProductEditLimits.MaxImageBytes`) |
| A collector's avatar | `avatars` | 5 MB |
| A wish's image | `wishlist` | 5 MB |

## Accepting a file
- The decorator refuses with `400` a missing file, a file over the limit, and a type `ImageUploadTypes.IsAllowed` does
  not know.
- **The types are JPEG, PNG and WebP** (`ImageUploadTypes`). Never SVG: it can hold a script, which would run on our own
  address.
- **The client's file name is never used.** The stored name is a new GUID with the extension of the checked content type
  (`ImageUploadTypes.TryGetExtension`), so nobody can store an `.html`.
- The exception: `WishListValidationDecorator` and `WishListService` each keep a list of the same types of their own. New
  code uses `ImageUploadTypes`.

## An address of an image
- **A request never brings an address that is stored as it came:** an image from another site would make every viewer's
  browser load it (#131). Take the id of the thing whose image it is (`LinkImageRequest.ProductId`), or accept only an
  upload of ours with `UploadFolder.IsFileUrl`.
- **An address becomes a file only through `UploadFolder.FilePathOf`** (`BottleUploads.FilePathOf` for bottles). It gives
  null for anything outside the folder, such as a path with `..`, so nothing else is read or deleted (#134).
- Known gap: #297. A wish stores any address it is sent, and every collector who opens "Търсене" loads it.

## Removing a file
- Only a deleted bottle image and a deleted distillery photo remove their file. A replaced avatar, cover, product image
  or wish image stays on the disk.
- A file goes only when nothing else shows it: a bottle can show the very file of a product or of another bottle
  (`.claude/rules/domain/bottles.md`, Image endpoints).
- A file that cannot be removed never fails the request. New code does as the distillery photo does: the row is saved
  first, and a warning is logged. The bottle image removes its file just before the save and ignores a failure.

## A new upload endpoint
- It joins the `Endpoint` enum and the theories in `VirtualBar.HttpTests/Uploads/UploadTests.cs`
  (`.claude/rules/testing/http.md`).
- Its form offers only the three types and checks the file before sending it, as `arePhotos` in
  `src/lib/bottlePhotos.ts` does for the bottle panel and the add form (#299).
