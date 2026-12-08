// expect: q7s1,zs1,zs1,q5s2,zs2, zs1,zs1,q5s2,zs2, zs1,zs1,q5s2,zs2, zs1,zs1,zs2,
// The arena tuple holding the pattern owner's duplicate is built in one arm of a conditional
// argument: the duplicate does not dominate the call, so it is kept in a local of its own that
// holds zero on the other arm, and released after the call when present. Every group is read
// correctly and the program ends with no live cell.
type Def =
    | id: Int
    | sourceName: Str
    | qualifiedName: Str

let recursive named name index =
    match index with
        | [] -> []
        | (key, defs) :: rest ->
            if key == name
            then defs
            else named(name)(rest)

let put (key: Str) (entry: (Def, List(Def))) index =
    match entry with
        | (d, ds) -> (key, d :: ds) :: index

let recursive indexByName (defs: List(Def)) index =
    match defs with
        | [] -> index
        | (Def { sourceName = sourceName, id = id } as definition) :: rest ->
            index
            |> put(sourceName)(if id > 4
            then (definition, named(sourceName)(index))
            else (Def(id = 0, sourceName = sourceName, qualifiedName = "z"), named(sourceName)(index)))
            |> indexByName(rest)

let recursive make (n: Int) acc =
    if n == 0
    then acc
    else make(n - 1)(Def(id = n, sourceName = "s" + Ashes.Text.fromInt(n % 3), qualifiedName = "q" + Ashes.Text.fromInt(n)) :: acc)

let recursive noise (k: Int) acc =
    if k == 0
    then acc
    else noise(k - 1)(Def(id = k, sourceName = "n", qualifiedName = "noise" + Ashes.Text.fromInt(k)) :: acc)

let recursive describe (defs: List(Def)) =
    match defs with
        | [] -> ""
        | Def { qualifiedName = q, sourceName = s } :: rest -> q + s + "," + describe(rest)

let probe (n: Int) =
    (let index =
        indexByName(make(n)([]))([])
    in
        let junk = noise(1000)([])
        in
            match junk with
                | _ :: _ ->
                    describe(named("s1")(index)) + describe(named("s2")(index))
                | [] -> "none")

let recursive loop (n: Int) (acc: Str) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n + 3) + " ")

""
|> loop(4)
|> Ashes.IO.print
