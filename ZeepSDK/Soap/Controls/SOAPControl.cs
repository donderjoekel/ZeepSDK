using System;
using System.Collections.Generic;
using Imui.Controls;
using Imui.Core;
using MoonSharp.Interpreter;

namespace ZeepSDK.Soap.Controls
{
    internal abstract class SOAPControl
    {
        public string ControlId { get; }

        /// <summary>
        /// Optional explicit width/height from the control table, 0 meaning "let Imui
        /// decide". Only the controls that can honour a size read these.
        /// </summary>
        public float Width { get; set; }

        public float Height { get; set; }

        /// <summary>
        /// Optional hover tooltip. Applied by <see cref="Draw"/> after the control has
        /// drawn, so every control gets it without implementing anything.
        /// </summary>
        public string Tooltip { get; set; }

        protected readonly SOAPEventBus events;
        protected readonly string windowId;

        protected SOAPControl(
            string windowId,
            string controlId,
            SOAPEventBus events)
        {
            this.windowId = windowId;
            ControlId = controlId;
            this.events = events;
        }

        /// <summary>True when the control table asked for an explicit size.</summary>
        protected bool HasSize => Width > 0f || Height > 0f;

        /// <summary>
        /// Turns Width/Height into an ImSize for the controls that take one. A missing
        /// dimension is filled in from the layout rather than left at zero, because
        /// ImSizeMode applies to both axes at once: a Fixed size with Height 0 would
        /// collapse the control. This is what lets a table say width alone.
        /// </summary>
        protected ImSize ResolveSize(ImGui gui)
        {
            if (!HasSize)
                return default;

            return new ImSize(
                Width > 0f ? Width : gui.GetLayoutWidth(),
                Height > 0f ? Height : gui.GetRowHeight());
        }

        /// <summary>
        /// The same resolution as <see cref="ResolveSize"/>, as a laid-out rect, for
        /// controls that have no ImSize overload and take a rect instead.
        /// </summary>
        protected ImRect ResolveRect(ImGui gui)
        {
            return gui.AddLayoutRect(
                Width > 0f ? Width : gui.GetLayoutWidth(),
                Height > 0f ? Height : gui.GetRowHeight());
        }

        /// <summary>
        /// Draws the control and then its tooltip. Deliberately not virtual: every call
        /// site goes through here, so tooltips work for nested children too without
        /// each container having to remember.
        /// </summary>
        public void Draw(ImGui gui)
        {
            DrawControl(gui);

            if (!HandlesOwnTooltip && !string.IsNullOrEmpty(Tooltip))
                gui.TooltipAtLastControl(Tooltip);
        }

        /// <summary>
        /// Set by controls that cannot use TooltipAtLastControl because they register
        /// something of their own after the part worth hovering, and so must place their
        /// tooltip themselves.
        /// </summary>
        protected virtual bool HandlesOwnTooltip => false;

        /// <summary>
        /// Controls nested inside this one. Empty for everything that is not a
        /// container, so a search can walk the tree without knowing the types.
        /// </summary>
        public virtual IEnumerable<SOAPControl> Children => Array.Empty<SOAPControl>();

        /// <summary>
        /// True for controls that hold a value a script can read or write.
        /// </summary>
        public virtual bool HasValue => false;

        /// <summary>
        /// Reads the control's current value. Writes are silent by design: SetValue does
        /// not emit an event, because an event means the user did something, and a
        /// script reacting to its own write would re-enter its own handler.
        /// </summary>
        public virtual DynValue GetValue() => DynValue.Nil;

        public virtual void SetValue(DynValue value)
        {
        }

        protected abstract void DrawControl(ImGui gui);
    }
}
