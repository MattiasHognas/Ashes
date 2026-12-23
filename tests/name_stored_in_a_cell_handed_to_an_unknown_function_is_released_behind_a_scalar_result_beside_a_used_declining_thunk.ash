// expect: used! 11 true 2.5 y7 7 y7:7 y7 | 1000 0,20,40,20700 y7y7 5000
// A name matched out of an option is stored in a cell handed to a function the caller cannot name,
// whose record result is only read. The function returns an Int, a Bool or a Float, a word that
// reaches nothing, so the reference the cell took is released before the return; it was kept as
// for a result that could point into the cell. Beside them the same function returns the name itself,
// a slice of it, a record around it and the cell: those results do reach it, and are read after a
// thousand further allocations, one by one, in recursions of zero, one, two and many steps, and
// from a list a loop keeps them in.
// The declining helper is used: called once, its result printed before the rest.
type Ex =
    | Var(Str)
    | Lit(Int)

type Lowered =
    | temp: Int
    | name: Str
    | cell: Ex

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive active (name: Str) (entries: List((Str, Str))) =
    match entries with
        | [] -> None
        | (key, binding) :: rest ->
            if key == name
            then Some(binding)
            else active(name)(rest)

let entriesOf (k: Int) = [("a", "x" + Ashes.Text.fromInt(k)), ("b", "y" + Ashes.Text.fromInt(k))]

let lowerEx (e: Ex) (n: Int) =
    match e with
        | Var(s) -> Lowered(temp = n, name = s, cell = e)
        | Lit(i) -> Lowered(temp = i, name = "lit", cell = e)

let asInt lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) ->
            match lower(Var(binding))(k + 2) with
                | Lowered { temp = temp, name = kept } -> temp + Ashes.Text.byteLength(kept)
        | None -> 0

let asBool lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) ->
            match lower(Var(binding))(k) with
                | Lowered { temp = temp, name = kept } -> Ashes.Text.byteLength(kept) < temp
        | None -> false

let asFloat lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) ->
            match lower(Var(binding))(k) with
                | Lowered { name = kept } ->
                    if Ashes.Text.byteLength(kept) == 2
                    then 2.5
                    else 1.5
        | None -> 0.0

let asName lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) ->
            match lower(Var(binding))(k) with
                | Lowered { name = kept } -> kept
        | None -> "none"

let asSlice lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) ->
            match lower(Var(binding))(k) with
                | Lowered { name = kept } ->
                    match Ashes.Text.unconsText(kept) with
                        | Some((_, rest)) -> rest
                        | None -> "empty"
        | None -> "none"

let asRecord lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) -> lower(Var(binding))(k)
        | None -> Lowered(temp = 0, name = "none", cell = Lit(0))

let asCell lower (k: Int) =
    match k
    |> entriesOf
    |> active("b") with
        | Some(binding) ->
            match lower(Var(binding))(k) with
                | Lowered { cell = cell } -> cell
        | None -> Lit(0)

let showCell (e: Ex) =
    match e with
        | Var(s) -> s
        | Lit(i) -> Ashes.Text.fromInt(i)

let showRecord (r: Lowered) = r.name + ":" + Ashes.Text.fromInt(r.temp)

let size (s: Str) = Ashes.Text.byteLength(s)

let recursive total (n: Int) =
    if n <= 0
    then 0
    else
        let k = n % 10
        in
            let flag =
                if asBool(lowerEx)(k)
                then 1
                else 0
            in
                flag + asInt(lowerEx)(7) + size(asName(lowerEx)(k)) + size(asSlice(lowerEx)(k)) + size(k
                |> asRecord(lowerEx)
                |> showRecord) + size(k
                |> asCell(lowerEx)
                |> showCell) + total(n - 1)

let recursive keep (n: Int) acc =
    if n <= 0
    then acc
    else
        keep(n - 1)(asName(lowerEx)(n % 10) :: asSlice(lowerEx)(n % 10) :: showCell(asCell(lowerEx)(n % 10)) :: acc)

let recursive noise (n: Int) acc =
    if n == 0
    then acc
    else noise(n - 1)(Ashes.Text.fromInt(n) :: acc)

let name = asName(lowerEx)(7)

let slice = asSlice(lowerEx)(7)

let record = asRecord(lowerEx)(7)

let cell = asCell(lowerEx)(7)

let many = keep(1000)([])

let count =
    []
    |> noise(1000)
    |> Ashes.Collection.List.length

let text n =
    n
    |> total
    |> Ashes.Text.fromInt

let flagText =
    if asBool(lowerEx)(7)
    then "true"
    else "false"

Ashes.IO.print(Ashes.Text.fromInt(asInt(lowerEx)(7)) + " " + flagText + " " + Ashes.Text.fromFloat(asFloat(lowerEx)(7)) + " " + name + " " + slice + " " + showRecord(record) + " " + showCell(cell) + " | " + Ashes.Text.fromInt(count) + " " + text(0) + "," + text(1) + "," + text(2) + "," + text(1000) + " " + name + record.name + " " + Ashes.Text.fromInt(many
|> Ashes.Text.join("")
|> size))
