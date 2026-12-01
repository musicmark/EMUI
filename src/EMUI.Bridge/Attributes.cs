// SPDX-License-Identifier: LGPL-3.0-or-later
using System;

namespace EMUI.Attributes {
    /// <summary>
    /// partial 클래스를 .emui 창에 연결합니다. EMUI.Generator가 <c>Ids</c>, 정적 바인딩,
    /// <c>ResetAllToDefaults()</c>, 조건 평가, <see cref="EMUI.Bridge.IEmuiGeneratedWindow"/> 구현을 생성합니다.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class EmuiWindowAttribute : Attribute {
        /// <param name="path">프로젝트 기준 .emui 경로 (예: "UI/settings.emui").</param>
        public EmuiWindowAttribute(string path) { Path = path; }
        public string Path { get; }
        public string? ModId { get; set; }
        public string? DisplayName { get; set; }
    }

    /// <summary>위젯 값을 프로퍼티에 바인딩합니다. 허용 타입은 spec/EMUI_FORMAT.md §2.4.</summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
    public sealed class EmuiBindAttribute : Attribute {
        public EmuiBindAttribute(string id) { Id = id; }
        public string Id { get; }
        /// <summary>true면 auto_persist 모듈이 값을 저장·복원합니다 (피처 비활성 시 EMUI019).</summary>
        public bool Persist { get; set; }
    }

    /// <summary>button 클릭 처리기. 시그니처: <c>void M()</c>.</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class EmuiActionAttribute : Attribute {
        public EmuiActionAttribute(string id) { Id = id; }
        public string Id { get; }
    }

    /// <summary>값 검증기. 시그니처: <c>bool M(T prev, T next)</c>. false면 이전 값으로 롤백.</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class EmuiValidateAttribute : Attribute {
        public EmuiValidateAttribute(string id) { Id = id; }
        public string Id { get; }
    }

    /// <summary>값 변경 알림. 시그니처: <c>void M(T value)</c> 또는 <c>void M()</c>.</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class EmuiOnChangedAttribute : Attribute {
        public EmuiOnChangedAttribute(string id) { Id = id; }
        public string Id { get; }
    }
}
