// expect: q7s1,q4s1,q1s1,q5s2,q2s2, q4s1,q1s1,q5s2,q2s2, q4s1,q1s1,q5s2,q2s2, q4s1,q1s1,q2s2,
// The pattern owner's duplicate is the first element of an arena tuple argument, taken before
// the second element's nested lookup call emits its retain test. The definitions list is built
// inside the call and released, a thousand other definitions are allocated, then every group is
// read: the duplicate is released after the insert, which holds its own reference.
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
        | (Def { sourceName = sourceName } as definition) :: rest ->
            index
            |> put(sourceName)((definition, named(sourceName)(index)))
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
