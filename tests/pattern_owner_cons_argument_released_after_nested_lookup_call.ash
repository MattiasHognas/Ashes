// expect: q7 q4 q4 q4
// A loop files each definition, matched with an as-pattern, onto the front of the group a
// lookup call returns: the cons is an arena call argument holding the pattern owner's reference,
// and the lookup's retain test of the name is a closed branch before it. The reference is
// released after the call, which holds its own.
type Def =
    | id: Int
    | sourceName: Str
    | qualifiedName: Str

type Index =
    | Leaf
    | Node(Str, List(Def), Index)

let recursive named (name: Str) (index: Index) =
    match index with
        | Leaf -> []
        | Node(key, defs, rest) ->
            if key == name
            then defs
            else named(name)(rest)

let put (key: Str) (defs: List(Def)) (index: Index) = Node(key)(defs)(index)

let recursive indexByName (defs: List(Def)) (index: Index) =
    match defs with
        | [] -> index
        | (Def { sourceName = sourceName } as definition) :: rest ->
            index
            |> put(sourceName)(definition :: named(sourceName)(index))
            |> indexByName(rest)

let recursive make (n: Int) acc =
    if n == 0
    then acc
    else make(n - 1)(Def(id = n, sourceName = "s" + Ashes.Text.fromInt(n % 3), qualifiedName = "q" + Ashes.Text.fromInt(n)) :: acc)

let probe (n: Int) =
    (let defs = make(n)([])
    in
        let index = indexByName(defs)(Leaf)
        in
            match named("s1")(index) with
                | Def { qualifiedName = q } :: _ -> q
                | [] -> "none")

let recursive loop (n: Int) (acc: Str) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n + 3) + " ")

""
|> loop(4)
|> Ashes.IO.print
