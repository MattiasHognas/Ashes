// expect: found C after 1000
// A merged group's dispatch walks one member's list parameter by its tail and refills it from a
// fresh call result in a sibling: the parameter is placed on the reference-counted heap. The head
// the walk returns must outlive the list's release and a thousand later allocations.
let recursive lookupDecl (name: Str) (decls: List((Str, List(Str)))) =
    match decls with
        | [] -> None
        | (k, supers) :: tail ->
            if k + "" == name
            then Some(supers)
            else lookupDecl(name)(tail)

let recursive findInReqs reqs decls depth =
    match reqs with
        | [] -> None
        | name :: tail ->
            if depth > 3
            then Some(name)
            else
                match findCycle(name)(decls)(depth + 1) with
                    | Some(c) -> Some(c)
                    | None -> findInReqs(tail)(decls)(depth)
and findCycle name decls depth =
    match lookupDecl(name)(decls) with
        | None -> None
        | Some(supers) -> findInReqs(supers)(decls)(depth)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: [])

let decls = [("A", ["B"]), ("B", ["C"]), ("C", ["q" + Ashes.Text.fromInt(7), "A"])]

let found =
    match findCycle("A")(decls)(0) with
        | Some(c) -> c
        | None -> "none"

let churned = churn(1000)([])

Ashes.IO.print("found " + found + " after " + Ashes.Text.fromInt(churned * 1000))
