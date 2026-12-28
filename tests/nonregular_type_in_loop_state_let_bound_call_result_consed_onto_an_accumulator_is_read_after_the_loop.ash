// expect: 103 1000 1248 e102 3 | 103 1000 1251 k102 306 | 103 1000 418 | 0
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

let recursive both (variables: List(Int)) (entries: List(Entry)) (labels: List(Str)) (state: State) =
    match variables with
        | [] -> (state, entries, labels)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    let made = entry(v)(nextSupply)
                    in both(rest)(made :: made :: entries)(made.label :: labels)((state with supply = nextSupply))

let recursive sumEntries (xs: List(Entry)) (acc: Int) =
    match xs with
        | [] -> acc
        | e :: rest ->
            match e.from with
                | s -> sumEntries(rest)(acc + e.id + Ashes.Text.length(e.label) + s.nextId + count(s.notes)(0))

let recursive gather (variables: List(Int)) (entries: List(Entry)) (labels: List(Str)) (options: List(Maybe(Supply))) (state: State) =
    match variables with
        | [] -> (state, entries, labels, options)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    let made = entry(v + 1)(nextSupply)
                    in gather(rest)(entry(v)(nextSupply) :: made :: entries)(label(v) :: labels)(Some(nextSupply) :: options)((state with supply = nextSupply))

let recursive some (variables: List(Int)) (entries: List(Entry)) (state: State) =
    match variables with
        | [] -> (state, entries)
        | variable :: rest ->
            match fresh(state.supply) with
                | (v, nextSupply) ->
                    let made = entry(v)(nextSupply)
                    in
                        some(rest)(if v > 100
                        then made :: entries
                        else entries)((state with supply = nextSupply))

let recursive sumOptions (xs: List(Maybe(Supply))) (acc: Int) =
    match xs with
        | [] -> acc
        | Some(s) :: rest -> sumOptions(rest)(acc + s.nextId)
        | None :: rest -> sumOptions(rest)(acc)

let twice =
    match both(range(3)([]))([])([])(start) with
        | (st, entries, labels) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) ->
                    Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(sumEntries(entries)(0)) + " " + firstOr(labels) + " " + Ashes.Text.fromInt(count(labels)(0))

let gathered =
    match gather(range(3)([]))([])([])([])(start) with
        | (st, entries, labels, options) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) ->
                    Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(sumEntries(entries)(0)) + " " + firstOr(labels) + " " + Ashes.Text.fromInt(sumOptions(options)(0))

let sometimes =
    match some(range(3)([]))([])(start) with
        | (st, entries) ->
            match (count(churn(1000)([]))(0), st.supply) with
                | (n, sup) ->
                    Ashes.Text.fromInt(sup.nextId) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.fromInt(sumEntries(entries)(0))

let none =
    match both([])([])([])(start) with
        | (st, entries, labels) -> Ashes.Text.fromInt(count(labels)(0) + sumEntries(entries)(0))

Ashes.IO.print(twice + " | " + gathered + " | " + sometimes + " | " + none)
