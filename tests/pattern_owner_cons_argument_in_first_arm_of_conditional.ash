// expect: none,d4,none,d2,none,d4,none,d2,none,
// The cons holding the pattern owner's duplicate is the first arm of a conditional argument, with
// no label before it: the duplicate is taken only on that arm, so it is released after the call
// only when that arm ran. The kept elements are read after the walked list is released and after
// further allocations.
type Def =
    | id: Int
    | name: Str

let recursive firstDef (defs: List(Def)) =
    match defs with
        | [] -> Def(id = 0, name = "none")
        | d :: _ -> d

let recursive walk (defs: List(Def)) (acc: List(Def)) =
    match defs with
        | [] -> acc
        | (Def { id = id } as definition) :: rest ->
            walk(rest)(firstDef(if id % 2 == 0
            then definition :: []
            else []) :: acc)

let recursive make (n: Int) acc =
    if n == 0
    then acc
    else make(n - 1)(Def(id = n, name = "d" + Ashes.Text.fromInt(n)) :: acc)

let recursive noise (k: Int) acc =
    if k == 0
    then acc
    else noise(k - 1)(Def(id = k, name = "noise" + Ashes.Text.fromInt(k)) :: acc)

let recursive show (defs: List(Def)) =
    match defs with
        | [] -> ""
        | Def { name = n } :: rest -> n + "," + show(rest)

let probe (n: Int) =
    (let kept =
        walk(make(n)([]))([])
    in
        let junk = noise(1000)([])
        in
            match junk with
                | _ :: _ -> show(kept)
                | [] -> "none")

Ashes.IO.print(probe(5) + probe(4))
