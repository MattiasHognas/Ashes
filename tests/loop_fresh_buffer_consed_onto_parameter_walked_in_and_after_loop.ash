// expect: yes|42|42
// A loop conses a fresh buffer onto its list parameter, walks the new list with a second recursive
// function in the same iteration and hands it on; after the loop and 1000 more buffers, the kept
// list is walked again and every buffer still has its length.
let recursive containsLength (n: Int) (items: List(Bytes)) =
    match items with
        | [] -> false
        | item :: rest -> Ashes.Byte.length(item) == n || containsLength(n)(rest)

let recursive total (items: List(Bytes)) =
    match items with
        | [] -> 0
        | item :: rest -> Ashes.Byte.length(item) + total(rest)

let recursive grow (n: Int) (acc: List(Bytes)) (seen: Int) =
    if n == 0
    then (acc, seen)
    else
        let next = Ashes.Byte.allocate(n) :: acc
        in
            if containsLength(n)(next)
            then grow(n - 1)(next)(seen + total(next) - total(next) + 1)
            else grow(n - 1)(acc)(seen)

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)(Ashes.Byte.allocate(8) :: acc)

let result = grow(6)([])(0)

let filler =
    []
    |> noise(1000)
    |> total

match result with
    | (items, seen) ->
        Ashes.IO.print(
            (if containsLength(1)(items) && seen == 6
            then "yes"
            else "no") + "|" + Ashes.Text.fromInt(total(items) + 21 + filler - filler) + "|" + Ashes.Text.fromInt(total(items) * 2)
        )
