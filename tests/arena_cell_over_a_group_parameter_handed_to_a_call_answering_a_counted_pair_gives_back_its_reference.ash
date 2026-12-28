// expect: 9 6
// A member of a recursive group wraps its text parameter in an optional and hands it to a function
// that filters a list of records by it and answers the list beside the state. The call answers a
// counted pair, so the reference the wrapper took is given back after the call: nothing stays
// live at exit.
import Ashes.Collection.List.filter
type Kind =
    | NoChildDrop
    | DropString
    | DropList
    deriving {Eq}

type Child =
    | fieldIndex: Int
    | dropKind: Kind
    | constructorName: Maybe(Str)

type Facts =
    | children: List(Child)

type Body =
    | instructions: List(Int)
    | nextTemp: Int
    | names: List(Str)

type Plan =
    | deepUnique: Bool
    | constructorName: Maybe(Str)

let recursive containsInt (sought: Int) values =
    match values with
        | [] -> false
        | value :: rest -> value == sought || containsInt(sought)(rest)

let factsIndexed (sem: Int) (body: Body) = (Facts(children = [Child(fieldIndex = 0, dropKind = DropString, constructorName = Some("Some")), Child(fieldIndex = 1, dropKind = NoChildDrop, constructorName = Some("Some")), Child(fieldIndex = 0, dropKind = DropList, constructorName = Some("Other" + Ashes.Text.fromInt(sem)))]), (body with nextTemp = body.nextTemp + 1))

let ownedChildren (constructorName: Maybe(Str)) (sem: Int) (body: Body) =
    match factsIndexed(sem)(body) with
        | (facts, queried) ->
            (filter(given (child: Child) -> child.dropKind != NoChildDrop && child.constructorName == constructorName)(facts.children), queried)

let emit (kind: Int) (body: Body) = body with instructions = kind :: body.instructions

let recursive emitFieldDrops (valueTemp: Int) (children: List(Child)) (body: Body) =
    match children with
        | [] -> body
        | child :: rest ->
            body
            |> emit(valueTemp + child.fieldIndex)
            |> emitFieldDrops(valueTemp)(rest)

let recursive emitKnown (valueTemp: Int) (named: Int) (constructorName: Str) (knownUnique: Bool) (excluded: List(Int)) (body: Body) =
    match ownedChildren(Some(constructorName))(named)(body) with
        | (allChildren, queried) ->
            emitRemaining(valueTemp)(named)(knownUnique)(filter(given (child: Child) -> !containsInt(child.fieldIndex)(excluded))(allChildren))(queried)
and emitRemaining (valueTemp: Int) (named: Int) (knownUnique: Bool) (remaining: List(Child)) (body: Body) =
    match remaining with
        | [] -> emit(named)(body)
        | children ->
            body
            |> emitFieldDrops(valueTemp)(children)
            |> emit(named)

let release (valueTemp: Int) (named: Int) (plan: Plan) (body: Body) =
    match plan with
        | Plan { deepUnique = deepUnique, constructorName = constructorName } ->
            match constructorName with
                | Some(constructor) -> (true, emitKnown(valueTemp)(named)(constructor)(deepUnique)([])(body))
                | None -> (false, body)

let recursive rounds (i: Int) names (body: Body) =
    match names with
        | [] -> body
        | name :: rest ->
            match release(i)(i * 3)(Plan(deepUnique = i % 2 == 0, constructorName = Some(name)))(body) with
                | (_done, next) -> rounds(i + 1)(rest)(next)

let recursive makeNames (i: Int) acc =
    if i <= 0
    then acc
    else makeNames(i - 1)(Ashes.Text.substring("SomeOther")(0)(4 + i % 2 * 5) :: acc)

let final =
    rounds(0)(makeNames(6)([]))(Body(instructions = [], nextTemp = 0, names = []))

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(final.instructions)) + " " + Ashes.Text.fromInt(final.nextTemp))
