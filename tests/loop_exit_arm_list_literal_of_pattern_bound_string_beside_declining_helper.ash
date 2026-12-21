// expect: 5n1,
// The loop exit arm list literal beside a used declining helper.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let usedLength = Ashes.Text.byteLength(usedThunk(0) + "")

type Item =
    | ItemAt(Int, Item)
    | ItemNames(Int)
    | ItemOther(Int)

let recursive mk n acc =
    if n == 0
    then acc
    else mk(n - 1)("n" + Ashes.Text.fromInt(n) :: acc)

let recursive soleOf (item: Item) =
    match item with
        | ItemAt(_span, inner) -> soleOf(inner)
        | ItemNames(k) ->
            match mk(k)([]) with
                | name :: [] -> [name]
                | _ -> []
        | _ -> []

let recursive joinAll xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + joinAll(rest)

Ashes.IO.print(Ashes.Text.fromInt(usedLength) + joinAll(ItemNames(1)
|> ItemAt(1)
|> soleOf) + joinAll(soleOf(ItemNames(2))))
