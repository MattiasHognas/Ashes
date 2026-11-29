// An if arm consing a freshly allocated byte buffer onto a list read out of a call's tuple result
// builds its cell in the arena; the join copies the cell onto the reference-counted heap, so the
// arm's own reference to the buffer is released behind that copy.
// expect: 7
let recursive build (n: Int) (acc: List(Bytes)) =
    if n == 0
    then (acc, 5)
    else build(n - 1)(Ashes.Byte.allocate(n) :: acc)

let recursive total (items: List(Bytes)) =
    match items with
        | [] -> 0
        | item :: rest -> Ashes.Byte.length(item) + total(rest)

let assemble (offsets: List(Int)) =
    match build(3)([]) with
        | (pieces, cursor) ->
            let padded =
                if cursor > 2
                then Ashes.Byte.allocate(1) :: pieces
                else pieces
            in total(padded)

[10, 20]
|> assemble
|> Ashes.IO.print
