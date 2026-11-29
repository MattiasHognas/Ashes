// expect: 1010
// A worklist of expressions walked by its consumed tail, refilled by cells consed onto a call's
// result (an application's callee before its arguments appended to the rest) and by a helper's
// result, is placed on the reference-counted heap: each back edge releases the list it replaces, and
// the arguments list the spine walk built is released with it.
import Ashes.Collection.List.append
type E =
    | EVar(Str)
    | ECall(E, E)
    | EAdd(E, E)
    | EAt(Int, E)

let recursive spine (expression: E) (arguments: List(E)) =
    match expression with
        | EAt(_span, inner) -> spine(inner)(arguments)
        | ECall(function, argument) -> spine(function)(argument :: arguments)
        | root -> (root, arguments)

let children (expression: E) =
    match expression with
        | EAdd(left, right) -> Some([left, right])
        | EVar(_name) -> Some([])
        | _ -> None

let recursive nodesOf (pending: List(E)) (nodes: List(E)) =
    match pending with
        | [] -> Some(nodes)
        | EAt(_span, inner) :: rest -> nodesOf(inner :: rest)(nodes)
        | (ECall(_function, _argument) as call) :: rest ->
            match spine(call)([]) with
                | (root, arguments) -> nodesOf(root :: append(arguments)(rest))(call :: nodes)
        | expression :: rest ->
            match children(expression) with
                | Some(found) ->
                    nodesOf(append(found)(rest))(expression :: nodes)
                | None -> None

let recursive build (n: Int) =
    if n == 0
    then EVar("x")
    else
        n - 1
        |> build
        |> EAdd(EVar("b")
        |> EAt(n)
        |> ECall(ECall(EVar("f"))(EVar("a" + Ashes.Text.fromInt(n)))))

let recursive count (items: List(E)) (n: Int) =
    match items with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let recursive rounds (k: Int) (total: Int) =
    if k == 0
    then total
    else
        match nodesOf([build(20)])([]) with
            | Some(nodes) -> rounds(k - 1)(total + count(nodes)(0))
            | None -> rounds(k - 1)(total)

0
|> rounds(10)
|> Ashes.IO.print
