// expect: 1=r;3=s;|1=r;|none|201006
// A loop whose call result is kept in an owned slot (`let pinned = match row with | None ->
// Some(substitution) | Some(formalRow) -> pin(..)(substitution)`) and whose successor is a name
// matched out of it: once the `None` arm's arena value froze the kept named successor, the
// refreshed predecessor stayed unreleased and its slot was overwritten from the third call on
// (1,200,058 cells live at exit). The successor is a part of the let's value, so the predecessor
// is released regardless of the flag. Called 0, 1, 2 and 100,000 times; the kept results are read
// after 1,000 further allocations.
type Sem =
    | SemInt
    | SemRow(List(Sem), Maybe(Sem))
    | SemFunction(Sem, Sem, Maybe(Sem))
    | SemVariable(Int)
    deriving {Eq}

let recursive quantifiedVariable id quantified =
    match quantified with
        | [] -> false
        | (candidate, _name) :: rest -> id == candidate || quantifiedVariable(id)(rest)

let recursive pinnedVariable id substitution =
    match substitution with
        | [] -> None
        | (candidate, semanticType) :: rest ->
            if id == candidate
            then Some(semanticType)
            else pinnedVariable(id)(rest)

let pinShape quantified formal actual substitution =
    match formal with
        | SemVariable(id) ->
            if quantifiedVariable(id)(quantified)
            then
                match pinnedVariable(id)(substitution) with
                    | None -> Some((id, actual) :: substitution)
                    | Some(earlier) ->
                        if earlier == actual
                        then Some(substitution)
                        else None
            else None
        | _ ->
            if formal == actual
            then Some(substitution)
            else None

let recursive pureRows quantified arity functionType substitution =
    if arity == 0
    then Some(substitution)
    else
        match functionType with
            | SemFunction(_parameter, result, row) ->
                let pinned =
                    match row with
                        | None -> Some(substitution)
                        | Some(formalRow) ->
                            pinShape(quantified)(formalRow)(SemRow([])(None))(substitution)
                in
                    match pinned with
                        | Some(next) -> pureRows(quantified)(arity - 1)(result)(next)
                        | None -> None
            | _ -> None

let arrow row result = SemFunction(SemInt)(result)(row)

let render result =
    match result with
        | Some(substitution) ->
            substitution |> Ashes.Collection.List.foldLeft(given (text) ->
                given (entry) ->
                    match entry with
                        | (id, _row) ->
                            Ashes.Text.fromInt(id) + (if id == 1
                            then "=r;"
                            else "=s;") + text)("")
        | None -> "none"

let count result =
    match result with
        | Some(substitution) -> Ashes.Collection.List.length(substitution)
        | None -> 100

let quantified = [(1, "r"), (3, "s")]

let r = Some(SemVariable(1))

let s = Some(SemVariable(3))

let frozen =
    SemInt
    |> arrow(r)
    |> arrow(s)
    |> arrow(None)
    |> arrow(r)
    |> arrow(s)
    |> arrow(r)
    |> arrow(r)
    |> arrow(None)

let recursive loop n acc =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + count(pureRows(quantified)(8)(frozen)([])))

let keptBoth = pureRows(quantified)(8)(frozen)([])

let keptOne =
    pureRows(quantified)(4)(SemInt
    |> arrow(r)
    |> arrow(r)
    |> arrow(r)
    |> arrow(None))([])

let keptNone =
    pureRows(quantified)(4)(SemInt
    |> arrow(Some(SemInt))
    |> arrow(r)
    |> arrow(r)
    |> arrow(None))([])

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let total = loop(0)(0) + loop(1)(0) + loop(2)(0) + loop(100000)(0)

Ashes.IO.print(render(keptBoth) + "|" + render(keptOne) + "|" + render(keptNone) + "|" + Ashes.Text.fromInt(total + burned))
