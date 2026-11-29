// expect: 2640
// A linker-shaped patch walk conses slices of a byte buffer onto a list accumulator. A slice is a
// fresh reference-counted copy its function made of a view (the view of the buffer it took), so
// the cell stores the block as it is instead of copying it again: the second copy left the
// first with no owner, one leaked block per slice.
type ResolvedPatch =
    | resolvedOffset: Int
    | resolvedBytes: Bytes

let sliceBytes (bytes: Bytes) (start: Int) (length: Int) =
    length
    |> Ashes.Byte.subText(bytes)(start)
    |> Ashes.Byte.fromText

let recursive patchPieces (bytes: Bytes) (patches: List(ResolvedPatch)) (cursor: Int) (acc: List(Bytes)) =
    match patches with
        | [] -> Ashes.Collection.List.reverse(sliceBytes(bytes)(cursor)(Ashes.Byte.length(bytes) - cursor) :: acc)
        | ResolvedPatch { resolvedOffset = offset, resolvedBytes = replacement } :: rest ->
            if offset < cursor || offset + Ashes.Byte.length(replacement) > Ashes.Byte.length(bytes)
            then Ashes.IO.panic("overlap")
            else patchPieces(bytes)(rest)(offset + Ashes.Byte.length(replacement))(replacement :: sliceBytes(bytes)(cursor)(offset - cursor) :: acc)

let recursive patchesFrom (n: Int) (acc: List(ResolvedPatch)) =
    if n == 0
    then acc
    else patchesFrom(n - 1)(ResolvedPatch(resolvedOffset = n * 8, resolvedBytes = Ashes.Byte.fromText("abcd")) :: acc)

let recursive total (items: List(Bytes)) (sum: Int) =
    match items with
        | [] -> sum
        | item :: rest -> total(rest)(sum + Ashes.Byte.length(item))

let source = Ashes.Byte.fromText("0123456789abcdefghijklmnopqrstuvwxyz0123456789abcdefghijklmnopqrstuvwxyz0123456789abcdef")

let recursive rounds (n: Int) (sum: Int) =
    if n == 0
    then sum
    else
        rounds(n - 1)(sum + total(patchPieces(source)(patchesFrom(9)([]))(0)([]))(0))

0
|> rounds(30)
|> Ashes.Text.fromInt
|> Ashes.IO.print
