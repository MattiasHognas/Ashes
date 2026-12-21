// expect: n1,
// A self-recursive loop whose exiting arm returns a list literal of a string bound by a pattern over a fresh list; the list is released in the arm and the result is copied out of the arena.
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

Ashes.IO.print(joinAll(ItemNames(1)
|> ItemAt(1)
|> soleOf) + joinAll(soleOf(ItemNames(2))))
