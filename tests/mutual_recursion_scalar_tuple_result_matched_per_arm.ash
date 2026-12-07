// expect: 200
// A recursive group's members return a tuple of two flags matched arm by arm, as a loop's exit
// successor check does, and a flag allocation loop matches the outer result per parameter and
// returns a state and list tuple of its own.
type Expr =
    | EVar(Str)
    | ELit(Int)
    | ECall(Str, List(Expr))
    | EIf(Expr, Expr, Expr)
    | EMatch(Expr, List((Str, Expr, Maybe(Expr))))

type State =
    | names: List(Str)
    | depth: Int

let recursive argumentAt (index: Int) (arguments: List(Expr)) =
    match arguments with
        | [] -> None
        | argument :: rest ->
            if index == 0
            then Some(argument)
            else argumentAt(index - 1)(rest)

let recursive successorsQualify (expression: Expr) (selfName: Str) (ordinal: Int) (name: Str) (arity: Int) (known: Bool) (state: State) =
    match expression with
        | EIf(_condition, thenBranch, elseBranch) ->
            match successorsQualify(thenBranch)(selfName)(ordinal)(name)(arity)(known)(state) with
                | (true, thenBuilds) ->
                    match successorsQualify(elseBranch)(selfName)(ordinal)(name)(arity)(known)(state) with
                        | (qualifies, elseBuilds) -> (qualifies, thenBuilds || elseBuilds)
                | failed -> failed
        | EMatch(scrutinee, arms) ->
            let onParameter =
                match scrutinee with
                    | EVar(candidate) -> candidate == name
                    | _ -> false
            in successorArmsQualify(arms)(onParameter)(selfName)(ordinal)(name)(arity)(known)(state)
        | ECall(callee, arguments) ->
            if callee == selfName
            then
                match argumentAt(ordinal)(arguments) with
                    | Some(ECall(_, _)) -> (known, true)
                    | Some(_) -> (true, false)
                    | None -> (false, false)
            else (true, false)
        | _ -> (true, false)
and successorArmsQualify (arms: List((Str, Expr, Maybe(Expr)))) (onParameter: Bool) (selfName: Str) (ordinal: Int) (name: Str) (arity: Int) (known: Bool) (state: State) =
    match arms with
        | [] -> (true, false)
        | (binder, body, _guard) :: rest ->
            if binder == name
            then (false, false)
            else
                match successorsQualify(body)(selfName)(ordinal)(name)(arity)(known || onParameter && binder == "Z")(state) with
                    | (true, armBuilds) ->
                        match successorArmsQualify(rest)(onParameter)(selfName)(ordinal)(name)(arity)(known)(state) with
                            | (qualifies, restBuilds) -> (qualifies, armBuilds || restBuilds)
                    | failed -> failed

let deeper (state: State) = state with depth = state.depth + 1

let recursive allocateFlags (names: List(Str)) (ordinal: Int) (body: Expr) (state: State) =
    match names with
        | name :: restNames ->
            match successorsQualify(body)("f")(ordinal)(name)(3)(false)(state) with
                | (true, true) ->
                    match state
                    |> deeper
                    |> allocateFlags(restNames)(ordinal + 1)(body) with
                        | (allocated, flags) -> (allocated, ordinal :: flags)
                | _ -> allocateFlags(restNames)(ordinal + 1)(body)(state)
        | [] -> (state, [])

let prepareFlags (body: Expr) (state: State) =
    if state.depth >= 0
    then allocateFlags(state.names)(0)(body)(state)
    else (state, [])

let sample =
    EMatch(EVar("q"))([("x", EMatch(EVar("q"))([("Z", ECall("f")([EVar("a"), ECall("g")([]), EVar("c")]), None), ("y", ELit(3), None)]), None), ("Z", ECall("f")([EVar("a"), ECall("g")([]), EVar("c")]), None), ("b", EIf(EVar("q"))(ECall("f")([ECall("h")([]), EVar("q"), EVar("c")]))(ELit(2)), None), ("c", ECall("f")([EVar("a"), EVar("p"), EVar("c")]), None)])

let recursive loop (n: Int) (count: Int) =
    if n == 0
    then count
    else
        match prepareFlags(sample)(State(names = ["p", "q", "r"], depth = 0)) with
            | (state, flags) -> loop(n - 1)(count + state.depth + Ashes.Collection.List.length(flags))

0
|> loop(100)
|> Ashes.IO.print
