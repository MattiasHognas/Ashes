// expect: q7 q4 q4 q4
// The same filing into a map: the definition matched with an as-pattern goes onto the front of
// the group the map holds for its name, a cons argument of the map's insert, and the pattern
// owner's reference it holds is released after the insert.
import Ashes.Collection.Map.MapTree
type Def =
    | id: Int
    | sourceName: Str
    | qualifiedName: Str

let definitionsNamed (name: Str) (index: MapTree(Str, List(Def))) =
    match Ashes.Collection.Map.getStr(name)(index) with
        | Some(definitions) -> definitions
        | None -> []

let recursive indexByName (defs: List(Def)) (index: MapTree(Str, List(Def))) =
    match defs with
        | [] -> index
        | (Def { sourceName = sourceName } as definition) :: rest ->
            index
            |> Ashes.Collection.Map.setStr(sourceName)(definition :: definitionsNamed(sourceName)(index))
            |> indexByName(rest)

let recursive make (n: Int) acc =
    if n == 0
    then acc
    else make(n - 1)(Def(id = n, sourceName = "s" + Ashes.Text.fromInt(n % 3), qualifiedName = "q" + Ashes.Text.fromInt(n)) :: acc)

let probe (n: Int) =
    (let defs = make(n)([])
    in
        let index = indexByName(defs)(Ashes.Collection.Map.empty)
        in
            match definitionsNamed("s1")(index) with
                | Def { qualifiedName = q } :: _ -> q
                | [] -> "none")

let recursive loop (n: Int) (acc: Str) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n + 3) + " ")

""
|> loop(4)
|> Ashes.IO.print
