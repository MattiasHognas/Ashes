// expect: name1,name2,name3,name4|name1,name2,name3|8893|1000 stored! t12
// A counted string bound by an arm of a loop is handed to a helper whose result keeps it, in a
// function lowered after one that passes a let-built list to a declined closure as an arena copy.
// What lowering knows about the copy belongs to the function that made it: the later function's
// string keeps its ownership word and the reference retained for the call is released. The loop
// runs 1,000 times and the results are read after 1,000 further allocations. The sum in `restricted`
// gives the copy the temp number the loop's string has; `tagged` has the program lowered with the
// declined closure types known, which is when the copy is made.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("stored")]

let recursive runAll thunks =
    match thunks with
        | [] -> ""
        | t :: rest -> t("") + runAll(rest)

let tagged (n: Int) =
    (let tag = "t" + Ashes.Text.fromInt(n)
    in
        let h1 =
            given (y: Str) -> tag + y
        in
            given (x: Int) ->
                x
                |> Ashes.Text.fromInt
                |> h1)

let tag1 = tagged(1)

type Source =
    | Label(Str)
    | Word(Str, Int)
    | Unknown

type Resolution =
    | Known(Str)
    | Pending
    | Conflict

let recursive mapAll f xs =
    match xs with
        | [] -> []
        | h :: t -> f(h) :: mapAll(f)(t)

let recursive nameList (n: Int) acc =
    if n <= 0
    then acc
    else nameList(n - 1)("name" + Ashes.Text.fromInt(n) :: acc)

let recursive has (name: Str) names =
    match names with
        | [] -> false
        | first :: rest ->
            if first == name
            then true
            else has(name)(rest)

let keep (names: List(Str)) (name: Str) =
    if has(name)(names)
    then name
    else "-"

let restricted (n: Int) =
    (let names = nameList(-1 + n + 1 + 1 - 1 + 1 - 1 + 1 - 1 + 1 - 1 + 1 - 1 + 1 - 1 + 1 - 1 + 1 - 1 + 1)([])
    in
        []
        |> nameList(n + 1)
        |> mapAll(keep(names)))

let agree (label: Str) (agreed: Maybe(Str)) =
    match agreed with
        | None -> Some(Some(label))
        | Some(previous) ->
            if previous == label
            then Some(agreed)
            else None

let recursive resolve (sources: List(Source)) (agreed: Maybe(Str)) (pending: Bool) =
    match sources with
        | [] ->
            if pending
            then Pending
            else
                match agreed with
                    | Some(label) -> Known(label)
                    | None -> Pending
        | source :: tail ->
            match source with
                | Unknown -> Conflict
                | Label(label) ->
                    match agree(label)(agreed) with
                        | Some(next) -> resolve(tail)(next)(pending)
                        | None -> Conflict
                | Word(_, _) -> resolve(tail)(agreed)(true)

let recursive loop (i: Int) (total: Int) =
    if i <= 0
    then total
    else
        let name = "label_" + Ashes.Text.fromInt(i)
        in
            match resolve([Label(name), Label(name)])(None)(false) with
                | Known(label) -> loop(i - 1)(total + Ashes.Text.byteLength(label))
                | _ -> loop(i - 1)(total)

let first = restricted(3)

let second = restricted(2)

let total = loop(1000)(0)

let noise =
    []
    |> nameList(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(Ashes.Text.join(",")(first) + "|" + Ashes.Text.join(",")(second) + "|" + Ashes.Text.fromInt(total) + "|" + Ashes.Text.fromInt(noise) + " " + runAll(storedThunks) + " " + tag1(2))
