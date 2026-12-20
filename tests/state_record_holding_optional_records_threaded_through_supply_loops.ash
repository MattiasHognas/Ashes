// expect: (v103 -> (v104 -> (v105 -> end))) 106 l 1000 12|(v103 -> (v104 -> (v105 -> end))) 106 l 1000 12|(v100 -> (v101 -> end)) 102 t
type Ty =
    | TInt
    | TVar(Int)
    | TCon(Str)
    | TList(Ty)
    | TFun(Ty, Ty, Maybe(Ty))
    deriving {Eq, Show}

type Flow =
    | Source(List(Int), List(Int))
    | Agg(List((Str, Flow)))
    | Unknown
    deriving {Eq, Show}

type Supply =
    | nextId: Int
    | currentNode: Int
    | notes: List((Int, Str))
    | sites: List((Int, List((Ty, Int))))
    | flows: List((Int, Flow))
    deriving {Eq, Show}

type Inner =
    | pair: Maybe((Int, Int))
    | tag: Str

type State =
    | a: Int
    | b: Str
    | c: List(Int)
    | d: List(Str)
    | e: Bool
    | f: Int
    | g: List((Str, Ty))
    | h: Str
    | i: Int
    | j: List(Ty)
    | supply: Supply
    | k: Maybe(Inner)
    | l: Str
    | m: List(Int)
    | n: Int
    | o: Str
    | p: List(Str)
    | q: Int
    | r: Int
    | s: Str
    | t: List(Int)
    | u: Int
    | v: Str
    | w: Int
    | x: Int

let fresh : Supply -> (Ty, Supply) =
    given (supply) -> (TVar(supply.nextId), (supply with nextId = supply.nextId + 1))

let recursive withFresh (arrow: Ty) (state: State) =
    match arrow with
        | TFun(_argument, result, row) ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    match withFresh(result)((state with supply = nextSupply)) with
                        | (resulted, freshResult) -> (resulted, TFun(v)(freshResult)(row))
        | other -> (state, other)

let recursive freshen (variables: List(Int)) (renaming: List((Int, Ty))) (state: State) =
    match variables with
        | [] -> (state, renaming)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) -> freshen(rest)((variable, v) :: renaming)((state with supply = nextSupply))

let openArrow (state: State) (arrow: Ty) =
    match arrow with
        | TFun(argument, result, row) ->
            match freshen([1, 2, 3])([])(state) with
                | (freshened, renaming) -> Some((freshened, TFun(argument)(result)(row), renaming))
        | _ -> None

let selfArrow (settled: Bool) (arrow: Ty) (state: State) =
    if settled
    then (state, arrow)
    else
        match openArrow(state)(arrow) with
            | Some((freshened, opened, _renaming)) ->
                match withFresh(opened)(freshened) with
                    | (parametered, shaped) -> (parametered, shaped)
            | None -> (state, arrow)

let recursive withFreshReadTwice (arrow: Ty) (state: State) =
    match arrow with
        | TFun(_argument, result, _row) ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    match withFreshReadTwice(result)((state with supply = nextSupply)) with
                        | (resulted, freshResult) -> (resulted, TFun(v)(freshResult)(Some(TVar(nextSupply.nextId))))
        | other -> (state, other)

let recursive show (t: Ty) =
    match t with
        | TInt -> "int"
        | TVar(n) -> "v" + Ashes.Text.fromInt(n)
        | TCon(s) -> s
        | TList(x) -> "[" + show(x) + "]"
        | TFun(a, b, _c) -> "(" + show(a) + " -> " + show(b) + ")"

let showRow (t: Ty) =
    match t with
        | TFun(_a, _b, Some(row)) -> show(row)
        | _ -> "-"

let recursive build (n: Int) (acc: Ty) =
    if n == 0
    then acc
    else
        Some(TCon("r"))
        |> TFun(TCon("a" + Ashes.Text.fromInt(n)))(acc)
        |> build(n - 1)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive count (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let start = State(a = 1, b = "b", c = [1, 2], d = ["x"], e = true, f = 2, g = [("k", TCon("z"))], h = "h", i = 3, j = [TVar(7)], supply = Supply(nextId = 100, currentNode = -1, notes = [(1, "n")], sites = [], flows = [(1, Unknown)]), k = Some(Inner(pair = Some((1, 2)), tag = "t")), l = "l", m = [5], n = 6, o = "o", p = ["p"], q = 7, r = 8, s = "s", t = [9], u = 10, v = "v", w = 11, x = 12)

let describe (result: (State, Ty)) =
    match result with
        | (st, ty) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) -> show(ty) + " " + Ashes.Text.fromInt(sup.nextId) + " " + st.l + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(st.x)

let tagOf (st: State) =
    match st.k with
        | Some(inner) -> inner.tag
        | None -> "none"

let first =
    start
    |> selfArrow(false)(build(3)(TCon("end")))
    |> describe

let second =
    start
    |> selfArrow(false)(build(3)(TCon("end")))
    |> describe

let third =
    match withFreshReadTwice(build(2)(TCon("end")))(start) with
        | (st, ty) ->
            match st.supply with
                | sup -> show(ty) + " " + Ashes.Text.fromInt(sup.nextId) + " " + tagOf(st)
in Ashes.IO.print(first + "|" + second + "|" + third)
