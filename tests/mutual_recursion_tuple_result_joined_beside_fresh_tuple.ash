// expect: 50
// A recursive group's member searches nested types and returns a flag with the names it visited;
// the sibling's non-tail call joins beside fresh tuples, and its owned result is taken over
// instead of retained: no tuple is left behind per level.
type SemType =
    | SBytes
    | SInt
    | SList(SemType)
    | STuple(List(SemType))
    | SNamed(Int, Str, List(SemType))
    deriving {Eq}

type State =
    | types: List((Str, List(SemType)))
    | tag: Str

let recursive containsName (name: Str) (names: List(Str)) =
    match names with
        | [] -> false
        | n :: rest ->
            if n == name
            then true
            else containsName(name)(rest)

let recursive fieldTypesOf (name: Str) (types: List((Str, List(SemType)))) =
    match types with
        | [] -> []
        | (n, fields) :: rest ->
            if n == name
            then fields
            else fieldTypesOf(name)(rest)

let resolveType (state: State) (t: SemType) = t

let recursive bytesLayoutSearch (semanticType: SemType) (path: List(Str)) (state: State) (done: List(Str)) =
    match resolveType(state)(semanticType) with
        | SBytes -> (true, done)
        | SList(element) -> bytesLayoutSearch(element)(path)(state)(done)
        | STuple(elements) -> anyBytesLayoutSearch(elements)(path)(state)(done)
        | SNamed(_id, name, arguments) ->
            if containsName(name)(path) || arguments == [] && containsName(name)(done)
            then (false, done)
            else
                match anyBytesLayoutSearch(fieldTypesOf(name)(state.types))(name :: path)(state)(done) with
                    | (true, searched) -> (true, searched)
                    | (false, searched) ->
                        if arguments == []
                        then (false, name :: searched)
                        else (false, searched)
        | _ -> (false, done)
and anyBytesLayoutSearch (types: List(SemType)) (path: List(Str)) (state: State) (done: List(Str)) =
    match types with
        | [] -> (false, done)
        | candidate :: rest ->
            match bytesLayoutSearch(candidate)(path)(state)(done) with
                | (true, searched) -> (true, searched)
                | (false, searched) -> anyBytesLayoutSearch(rest)(path)(state)(searched)

let containsBytesLayout (semanticType: SemType) (state: State) =
    match bytesLayoutSearch(semanticType)([])(state)([]) with
        | (found, _done) -> found

let state =
    State(types = [("A", [SInt, SNamed(1)("B")([]), []
    |> SNamed(2)("C")
    |> SList]), ("B", [SInt, STuple([SInt, SNamed(3)("C")([])])]), ("C", [SInt, SNamed(4)("D")([])]), ("D", [SInt]), ("E", [SNamed(5)("B")([]), SBytes])], tag = "t")

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        let a =
            if containsBytesLayout(SNamed(n)("A")([]))(state)
            then 1
            else 0
        in
            let e =
                if containsBytesLayout([]
                |> SNamed(n)("E")
                |> SList)(state)
                then 10
                else 0
            in loop(n - 1)(acc + a + e)

0
|> loop(5)
|> Ashes.Text.fromInt
|> Ashes.IO.print
