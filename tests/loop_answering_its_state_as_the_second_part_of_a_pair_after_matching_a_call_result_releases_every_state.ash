// expect: 7 26
// A search loop threads a record state and answers it as the second part of a pair, after matching
// the optional a helper call answered. The pair is no list cell: the state it stores is not kept
// as a list tail would be, and every state the rounds built is released by exit.
type Sem =
    | SemString
    | SemList(Sem)
    | SemTuple(List(Sem))
    | SemNamed(Int, Str, List(Sem))
    | SemOpaque(Str)
    | SemOther(Int)

type Kind =
    | DropClosure
    | Unsupported
    | DropPlain
    deriving {Eq}

type Step =
    | CheckChild(Sem, Kind)
    | VisitType(Sem)

type Facts =
    | containsResource: Bool
    | children: List((Sem, Kind))

type Body =
    | instructions: List(Int)
    | nextTemp: Int
    | names: List(Str)
    | shared: List((Int, Facts))

type Visited =
    | bare: List(Sem)
    | rendered: List((Str, Sem))

let recursive prependTypes types rest =
    match types with
        | [] -> rest
        | t :: more -> VisitType(t) :: prependTypes(more)(rest)

let recursive prependChildren children rest =
    match children with
        | [] -> rest
        | (t, k) :: more -> CheckChild(t)(k) :: prependChildren(more)(rest)

let recursive lookup (id: Int) entries =
    match entries with
        | [] -> None
        | (key, facts) :: rest ->
            if key == id
            then Some(facts)
            else lookup(id)(rest)

let factsIndexed sem (body: Body) =
    match sem with
        | SemNamed(id, name, arguments) ->
            match lookup(id)(body.shared) with
                | Some(facts) -> (facts, body)
                | None ->
                    let facts =
                        Facts(containsResource = id > 90, children = if id % 2 == 0
                        then [(SemString, DropPlain), (SemOther(id), DropClosure)]
                        else [(SemString, DropPlain), (SemList(SemString), DropPlain)])
                    in (facts, (body with shared = (id, facts) :: body.shared))
        | _ -> (Facts(containsResource = false, children = []), body)

let opaqueWord sem (body: Body) =
    match sem with
        | SemOpaque(name) -> (name == "h", (body with nextTemp = body.nextTemp + 1))
        | _ -> (false, body)

let recursive seen (id: Int) visited =
    match visited with
        | [] -> false
        | SemNamed(other, _n, _a) :: rest -> other == id || seen(id)(rest)
        | _ :: rest -> seen(id)(rest)

let status (id: Int) (visited: Visited) =
    if id < 0
    then None
    else
        visited.bare
        |> seen(id)
        |> Some

let constructorsOf (name: Str) (body: Body) =
    if name == ""
    then []
    else body.names

let withVisit sem (visited: Visited) = visited with bare = sem :: visited.bare

let recursive search pending visited body =
    match pending with
        | [] -> (Some(true), body)
        | CheckChild(_sem, DropClosure) :: _rest -> (Some(false), body)
        | CheckChild(_sem, Unsupported) :: _rest -> (Some(false), body)
        | CheckChild(sem, _kind) :: rest -> search(VisitType(sem) :: rest)(visited)(body)
        | VisitType(sem) :: rest ->
            match sem with
                | SemString -> search(rest)(visited)(body)
                | SemList(element) -> search(VisitType(element) :: rest)(visited)(body)
                | SemTuple(elements) ->
                    search(prependTypes(elements)(rest))(visited)(body)
                | SemNamed(id, name, _arguments) ->
                    match status(id)(visited) with
                        | None -> (None, body)
                        | Some(true) -> search(rest)(visited)(body)
                        | Some(false) ->
                            match factsIndexed(sem)(body) with
                                | (facts, queried) ->
                                    match (constructorsOf(name)(queried), facts) with
                                        | ([], _facts) -> (Some(false), queried)
                                        | (_constructors, Facts { containsResource = true }) -> (Some(false), queried)
                                        | (_constructors, Facts { children = children }) ->
                                            search(prependChildren(children)(rest))(withVisit(sem)(visited))(queried)
                | SemOpaque(_name) ->
                    match opaqueWord(sem)(body) with
                        | (true, queried) -> search(rest)(visited)(queried)
                        | (false, queried) -> (Some(false), queried)
                | other -> (Some(false), body)

let admissible (sem: Sem) (body: Body) =
    match search([VisitType(sem)])(Visited(bare = [], rendered = []))(body) with
        | (Some(answer), queried) -> (answer, queried)
        | (None, queried) -> (false, queried)

let recursive rounds (i: Int) (body: Body) (count: Int) =
    if i <= 0
    then (count, body)
    else
        let sem =
            if i % 4 == 0
            then SemNamed(i % 7)("n" + Ashes.Text.fromInt(i))([])
            else
                if i % 4 == 1
                then SemTuple([SemNamed(i % 5)("m")([]), SemOpaque("h"), SemNamed(i % 3)("k")([SemString])])
                else
                    if i % 4 == 2
                    then SemTuple([SemNamed(95)("r")([]), SemString])
                    else SemList(SemTuple([SemOpaque("h"), SemNamed(i % 11)("q")([]), SemOpaque("x")]))
        in
            match admissible(sem)(body) with
                | (true, queried) -> rounds(i - 1)((queried with nextTemp = queried.nextTemp + 1))(count + 1)
                | (false, queried) -> rounds(i - 1)(queried)(count)

match rounds(40)(Body(instructions = [], nextTemp = 0, names = ["a" + Ashes.Text.fromInt(1)], shared = []))(0) with
    | (count, body) -> Ashes.IO.print(Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(body.nextTemp))
