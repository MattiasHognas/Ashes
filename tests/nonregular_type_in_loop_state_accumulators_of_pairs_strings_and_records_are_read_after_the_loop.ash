// expect: 103 1000 324 s102 4 309 309 seed! 15
type Nest(a) =
    | L(a)
    | N(Nest(List(a)))

type Supply =
    | nextId: Int
    | notes: List(Str)

type State =
    | supply: Supply
    | k: Maybe(Nest(Int))
    | l: Str

let fresh : Supply -> (Int, Supply) =
    given (supply) -> (supply.nextId, (supply with nextId = supply.nextId + 1))

let recursive freshen (variables: List(Int)) (renaming: List((Int, Int))) (state: State) =
    match variables with
        | [] -> (state, renaming)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) -> freshen(rest)((variable, v) :: renaming)((state with supply = nextSupply))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive count (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let recursive range (n: Int) (acc: List(Int)) =
    if n == 0
    then acc
    else range(n - 1)(n :: acc)

let firstOr (xs: List(Str)) =
    match xs with
        | x :: _ -> x
        | [] -> "none"

let start = State(supply = Supply(nextId = 100, notes = ["n" + "1"]), k = Some(N(L([7]))), l = "l" + "x")

type Entry =
    | id: Int
    | label: Str

let recursive gather (variables: List(Int)) (pairs: List((Int, Int))) (labels: List(Str)) (supplies: List(Supply)) (entries: List(Entry)) (state: State) =
    match variables with
        | [] -> (state, pairs, labels, supplies, entries)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) -> gather(rest)((variable, v) :: pairs)("s" + Ashes.Text.fromInt(v) :: labels)(nextSupply :: supplies)(Entry(id = v, label = "e" + Ashes.Text.fromInt(variable)) :: entries)((state with supply = nextSupply))

let recursive sumPairs (xs: List((Int, Int))) (acc: Int) =
    match xs with
        | [] -> acc
        | (a, b) :: rest -> sumPairs(rest)(acc + a + b)

let recursive sumSupplies (xs: List(Supply)) (acc: Int) =
    match xs with
        | [] -> acc
        | s :: rest -> sumSupplies(rest)(acc + s.nextId + count(s.notes)(0))

let recursive sumEntries (xs: List(Entry)) (acc: Int) =
    match xs with
        | [] -> acc
        | e :: rest -> sumEntries(rest)(acc + e.id + Ashes.Text.length(e.label))

let seedPairs = [(7, 8)]

let seedLabels = ["seed" + "!"]

match gather(range(3)([]))(seedPairs)(seedLabels)([])([])(start) with
    | (st, pairs, labels, supplies, entries) ->
        match (count(churn(1000)([]))(0), st.supply) with
            | (n, sup) ->
                Ashes.IO.print(Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(sumPairs(pairs)(0)) + " " + firstOr(labels) + " " + Ashes.Text.fromInt(count(labels)(0)) + " " + Ashes.Text.fromInt(sumSupplies(supplies)(0)) + " " + Ashes.Text.fromInt(sumEntries(entries)(0)) + " " + firstOr(seedLabels) + " " + Ashes.Text.fromInt(sumPairs(seedPairs)(0)))
