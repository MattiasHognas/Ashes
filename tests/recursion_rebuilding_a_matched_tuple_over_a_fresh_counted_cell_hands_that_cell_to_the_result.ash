// expect: k1/1,k1+/1,k2/1,k2+/1,k3/1,k3+/1,|6006
// Each level conses the matched tuple, rebuilt in the arena, over a fresh tuple cell built on the
// reference-counted heap (it holds a retain of `p`) over the deeper result. The result's copy onto
// the heap stops at that counted cell and takes over the one reference the arena cell held,
// instead of retaining it again and leaving the creation reference with nothing to release it.
let recursive dupAll (xs: List((Str, List(Str)))) =
    match xs with
        | [] -> []
        | (a, p) :: more -> (a, p) :: (a + "+", p) :: dupAll(more)

let recursive mk n acc =
    if n == 0
    then acc
    else mk(n - 1)(("k" + Ashes.Text.fromInt(n), ["p" + Ashes.Text.fromInt(n)]) :: acc)

let recursive render (xs: List((Str, List(Str)))) =
    match xs with
        | [] -> ""
        | (a, p) :: rest ->
            a + "/" + Ashes.Text.fromInt(Ashes.Collection.List.length(p)) + "," + render(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Collection.List.length([]
        |> mk(3)
        |> dupAll))

let kept =
    []
    |> mk(3)
    |> dupAll

let total = churn(1000)(0)

Ashes.IO.print(render(kept) + "|" + Ashes.Text.fromInt(Ashes.Collection.List.length(kept) + total))
