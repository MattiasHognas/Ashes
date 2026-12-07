// expect: 5140
// A recursive group's member returns a tuple of a flag and a list of names; its sibling's call is
// not a tail call and joins beside a fresh tuple, so the call's result is read at run time and
// taken over when reference-counted rather than retained. The list passed in is a part of a fresh
// record released right after the search, a thousand other records are allocated, and only then
// is the result's list read.
type Seed =
    | label: Str
    | names: List(Str)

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

let resolveType (t: SemType) = t

let table =
    [("A", [SInt, SNamed(1)("B")([]), []
    |> SNamed(2)("C")
    |> SList]), ("B", [SInt, STuple([SInt, SNamed(3)("C")([])])]), ("C", [SInt, SNamed(4)("D")([])]), ("D", [SInt]), ("E", [SNamed(5)("B")([]), SBytes])]

let recursive bytesLayoutSearch (semanticType: SemType) (path: List(Str)) (done: List(Str)) =
    match semanticType with
        | SBytes -> (true, done)
        | SList(element) -> bytesLayoutSearch(element)(path)(done)
        | STuple(elements) -> anyBytesLayoutSearch(elements)(path)(done)
        | SNamed(_id, name, arguments) ->
            if containsName(name)(path) || containsName(name)(done)
            then (false, done)
            else
                match anyBytesLayoutSearch(fieldTypesOf(name)(table))(name :: path)(done) with
                    | (true, searched) -> (true, searched)
                    | (false, searched) ->
                        if true
                        then (false, name :: searched)
                        else (false, searched)
        | _ -> (false, done)
and anyBytesLayoutSearch (types: List(SemType)) (path: List(Str)) (done: List(Str)) =
    match types with
        | [] -> (false, done)
        | candidate :: rest ->
            match bytesLayoutSearch(candidate)(path)(done) with
                | (true, searched) -> (true, searched)
                | (false, searched) -> anyBytesLayoutSearch(rest)(path)(searched)

let recursive noise (k: Int) acc =
    if k == 0
    then acc
    else noise(k - 1)(Seed(label = "noise" + Ashes.Text.fromInt(k), names = ["x" + Ashes.Text.fromInt(k)]) :: acc)

let recursive totalLength (names: List(Str)) (n: Int) =
    match names with
        | [] -> n
        | name :: rest -> totalLength(rest)(n + 1 + Ashes.Text.byteLength(name))

let searched (semanticType: SemType) (n: Int) =
    (let seed = Seed(label = "s" + Ashes.Text.fromInt(n), names = ["a" + Ashes.Text.fromInt(n), "bb" + Ashes.Text.fromInt(n)])
    in
        match seed with
            | Seed { names = names } -> bytesLayoutSearch(semanticType)([])(names))

let probe (semanticType: SemType) (n: Int) =
    match searched(semanticType)(n) with
        | (found, names) ->
            match noise(1000)([]) with
                | _ :: _ ->
                    if found
                    then totalLength(names)(1000)
                    else totalLength(names)(0)
                | [] -> 0

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + probe(SNamed(n)("A")([]))(n) + probe([]
        |> SNamed(n)("E")
        |> SList)(n))

0
|> loop(5)
|> Ashes.Text.fromInt
|> Ashes.IO.print
