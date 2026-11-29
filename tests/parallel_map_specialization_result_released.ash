// expect: 3494400
// A parallel map at a grain covering the whole list runs its specialization's sequential path.
// The specialization is applied raw, so its final call asks for an arena result: the list its
// body rebuilds on the reference-counted heap is copied out and released instead of left with no
// owner, one whole result list per call.
let recursive range lo hi =
    if lo >= hi
    then []
    else lo :: range(lo + 1)(hi)

let base = range(0)(64)

let recursive sumList xs =
    match xs with
        | [] -> 0
        | h :: t -> h + sumList(t)

let recursive loop i acc =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + sumList(Ashes.Task.Parallel.mapGrained(64)(given (x) -> x + i)(base)))

0
|> loop(300)
|> Ashes.Text.fromInt
|> Ashes.IO.print
