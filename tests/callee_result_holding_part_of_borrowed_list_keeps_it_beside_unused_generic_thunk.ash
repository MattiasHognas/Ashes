// A callee whose result does hold a part of the list it borrows (the head's name returned, captured by
// a closure in Some, stored in a record field, handed back through a helper, re-consed) keeps the
// caller's let-held list alive while the result is read after 1,000 further allocations.
// Beside the declining helper the guarded closure is an arena closure reading the borrowed pattern,
// which keeps the whole list: 13 cells stay live at exit (a leak, open).
// expect: a1|a2::rest:guarded|a3|a4|a5,|a6|0
type Pattern =
    | PVar(Str)
    | PCons(Pattern, Pattern)

type Holder =
    | name: Str
    | size: Int

let recursive describe (pattern: Pattern) =
    match pattern with
        | PVar(name) -> name
        | PCons(head, tail) -> describe(head) + "::" + describe(tail)

let thunk f x =
    given (_u) -> f(x)

let show error =
    match error with
        | Some(render) -> render(Unit)
        | None -> "none"

let headName (pattern: Pattern) =
    match pattern with
        | PVar(name) -> name
        | PCons(head, _tail) ->
            match head with
                | PVar(inner) -> inner
                | PCons(_a, _b) -> "deep"

let recursive firstName (cases: List((Pattern, Maybe(Int)))) =
    match cases with
        | [] -> "none"
        | (pattern, guard) :: rest ->
            match guard with
                | Some(_g) -> headName(pattern)
                | None -> firstName(rest)

let recursive firstGuarded (cases: List((Pattern, Maybe(Int)))) =
    match cases with
        | [] -> None
        | (pattern, guard) :: rest ->
            match guard with
                | Some(_g) ->
                    Some(given (u: Unit) -> describe(pattern) + ":guarded")
                | None -> firstGuarded(rest)

let holderOf (cases: List((Pattern, Maybe(Int)))) =
    match cases with
        | [] -> Holder(name = "none", size = 0)
        | _ :: rest -> Holder(name = firstName(rest), size = 1)

let same (s: Str) = s

let viaHelper (cases: List((Pattern, Maybe(Int)))) =
    cases
    |> firstName
    |> same

let recursive namesOf (cases: List((Pattern, Maybe(Int)))) (acc: List(Str)) =
    match cases with
        | [] -> acc
        | (pattern, guard) :: rest ->
            match guard with
                | Some(_g) -> namesOf(rest)(headName(pattern) :: acc)
                | None -> namesOf(rest)(acc)

let recursive joinAll (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | h :: t -> joinAll(t)(acc + h + ",")

let nameBeside (cases: List((Pattern, Maybe(Int)))) (other: List((Pattern, Maybe(Int)))) = firstName(cases)

let makeCases (n: Int) = [(PVar("e"), None), (PCons(PVar("a" + Ashes.Text.fromInt(n)))(PVar("rest")), Some(n))]

let nameOf (n: Int) =
    (let expanded = makeCases(n)
    in firstName(expanded))

let guardedOf (n: Int) =
    (let expanded = makeCases(n)
    in
        match firstGuarded(expanded) with
            | Some(render) -> Some(render)
            | None -> None)

let heldOf (n: Int) =
    (let expanded = makeCases(n)
    in holderOf(expanded))

let helperOf (n: Int) =
    (let expanded = makeCases(n)
    in viaHelper(expanded))

let listOf (n: Int) =
    (let expanded = makeCases(n)
    in namesOf(expanded)([]))

let twoOf (n: Int) =
    (let expanded = makeCases(n)
    in
        let second = makeCases(n + 10)
        in nameBeside(expanded)(second))

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let a = nameOf(1)

let b = guardedOf(2)

let c = heldOf(3)

let d = helperOf(4)

let e = listOf(5)

let g = twoOf(6)

let spent = noise(1000)(0)

Ashes.IO.print(a + "|" + show(b) + "|" + c.name + "|" + d + "|" + joinAll(e)("") + "|" + g + "|" + Ashes.Text.fromInt(spent - spent))
