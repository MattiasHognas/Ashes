// expect: 103 1000 309 n1 | 103 1000 321 | 103 1000 624 | 0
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

let recursive viaLet (variables: List(Int)) (renaming: List((Int, Int))) (state: State) =
    match variables with
        | [] -> (state, renaming)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    let next = (variable, v) :: renaming
                    in viaLet(rest)(next)((state with supply = nextSupply))

let recursive sumPairs (xs: List((Int, Int))) (acc: Int) =
    match xs with
        | [] -> acc
        | (a, b) :: rest -> sumPairs(rest)(acc + a + b)

let recursive chained (variables: List(Int)) (renaming: List((Int, Entry))) (state: State) =
    match variables with
        | [] -> (state, renaming)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    let made = entry(v)(nextSupply)
                    in
                        let pair = (variable, made)
                        in
                            let next = pair :: renaming
                            in chained(rest)(next)((state with supply = nextSupply))

let recursive sumEntryPairs (xs: List((Int, Entry))) (acc: Int) =
    match xs with
        | [] -> acc
        | (a, e) :: rest -> sumEntryPairs(rest)(acc + a + e.id + Ashes.Text.length(e.label))

let recursive sumEntries (xs: List(Entry)) (acc: Int) =
    match xs with
        | [] -> acc
        | e :: rest ->
            match e.from with
                | s -> sumEntries(rest)(acc + e.id + Ashes.Text.length(e.label) + s.nextId + count(s.notes)(0))

let recursive shadowed (variables: List(Int)) (entries: List(Entry)) (state: State) =
    match variables with
        | [] -> (state, entries)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    let entries = entry(v)(nextSupply) :: entries
                    in shadowed(rest)(entries)((state with supply = nextSupply))

let direct =
    match viaLet(range(3)([]))([])(start) with
        | (st, renaming) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) ->
                    Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(sumPairs(renaming)(0)) + " " + firstOr(sup.notes)

let through =
    match chained(range(3)([]))([])(start) with
        | (st, renaming) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) ->
                    Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(sumEntryPairs(renaming)(0))

let renamed =
    match shadowed(range(3)([]))([])(start) with
        | (st, entries) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) ->
                    Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(sumEntries(entries)(0))

let none =
    match chained([])([])(start) with
        | (st, renaming) ->
            0
            |> sumEntryPairs(renaming)
            |> Ashes.Text.fromInt

Ashes.IO.print(direct + " | " + through + " | " + renamed + " | " + none)
