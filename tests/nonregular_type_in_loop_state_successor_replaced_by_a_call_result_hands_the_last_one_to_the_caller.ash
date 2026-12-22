// expect: 102 1000 208 | 112 1000 228 876 | 0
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
    | from: Supply

let entry (v: Int) (supply: Supply) = Entry(id = v, label = "e" + Ashes.Text.fromInt(v), from = supply)

let label (v: Int) = "k" + Ashes.Text.fromInt(v)

let recursive sumEntries (xs: List(Entry)) (acc: Int) =
    match xs with
        | [] -> acc
        | e :: rest ->
            match e.from with
                | s -> sumEntries(rest)(acc + e.id + Ashes.Text.length(e.label) + s.nextId + count(s.notes)(0))

let recursive latest (variables: List(Int)) (entries: List(Entry)) (state: State) =
    match variables with
        | [] -> (state, entries)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    let made = entry(v)(nextSupply)
                    in latest(rest)([made])((state with supply = nextSupply))

let wrapped (n: Int) (state: State) =
    latest(range(n)([]))([])(state)

let recursive outer (rounds: Int) (state: State) (seen: List(Entry)) (total: Int) =
    if rounds == 0
    then (state, seen, total)
    else
        match wrapped(3)(state) with
            | (next, entries) -> outer(rounds - 1)(next)(entries)(total + sumEntries(entries)(0))

let once =
    match latest(range(2)([]))([])(start) with
        | (st, entries) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) ->
                    Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(sumEntries(entries)(0))

let rounds =
    match outer(4)(start)([])(0) with
        | (st, seen, total) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) ->
                    Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(sumEntries(seen)(0)) + " " + Ashes.Text.fromInt(total)

let none =
    match latest([])([])(start) with
        | (st, entries) ->
            0
            |> sumEntries(entries)
            |> Ashes.Text.fromInt

Ashes.IO.print(once + " | " + rounds + " | " + none)
